using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.DataverseBulkPipeline: the plugins of the records of a bulk request.
    /// </summary>
    public class TestDataverseBulkPipeline : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings bulkSettings;

        // A step in each stage of every write to a contact. Their runs and depth are read from the trace log.
        private static readonly int[] stages = { 10, 20, 40 };
        private static readonly MetaPlugin[] contactSteps =
            (from message in new[] { "Create", "Update", "Delete" }
             from stage in stages
             select new MetaPlugin
             {
                 PluginTypeAssemblyName = "TestPluginAssembly365",
                 AssemblyName = typeof(ContactRefuseInPostOp).FullName,
                 MessageName = message,
                 PrimaryEntity = "contact",
                 Rank = 100,
                 Stage = stage,
             }).ToArray();

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestDataverseBulkPipeline(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (bulkSettings == null)
                {
                    bulkSettings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.IPluginMetadata = s.IPluginMetadata.Concat(contactSteps).ToArray();
                        s.CustomApiPlugins = new[] { Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)) };
                        s.DataverseBulkPipeline = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(bulkSettings);
            admin = crm.GetAdminService();
        }

        private static EntityCollection Contacts(params Entity[] contacts) =>
            new EntityCollection(contacts) { EntityName = Contact.EntityLogicalName };

        /// <summary>Every bulk request on two contacts, with the messages of the per-record steps it runs.</summary>
        public static IEnumerable<object[]> BulkRequests()
        {
            object[] Bulk(string name, Func<Guid, Guid, OrganizationRequest> request, params string[] messages) => new object[] { name, request, messages };

            yield return Bulk("CreateMultiple", (a, b) => new CreateMultipleRequest { Targets = Contacts(new Contact { FirstName = "1" }, new Contact { FirstName = "2" }) }, "Create", "Create");
            yield return Bulk("UpdateMultiple", (a, b) => new UpdateMultipleRequest { Targets = Contacts(new Contact(a) { FirstName = "1" }, new Contact(b) { FirstName = "2" }) }, "Update", "Update");
            yield return Bulk("DeleteMultiple", (a, b) => new DeleteMultipleRequest { Targets = new EntityReferenceCollection { new EntityReference("contact", a), new EntityReference("contact", b) } }, "Delete", "Delete");
            yield return Bulk("UpsertMultiple", (a, b) => new UpsertMultipleRequest { Targets = Contacts(new Contact(a) { FirstName = "1" }, new Contact(Guid.NewGuid()) { FirstName = "2" }) }, "Update", "Create");
            yield return Bulk("Upsert", (a, b) => new UpsertRequest { Target = new Contact(a) { FirstName = "1" } }, "Update");
        }

        private OrganizationRequest OnTwoContacts(Func<Guid, Guid, OrganizationRequest> request)
        {
            var bulk = request(admin.Create(new Contact { FirstName = "A" }), admin.Create(new Contact { FirstName = "B" }));
            crm.ClearPluginTraceLog();
            return bulk;
        }

        private List<PluginTraceLog> Runs() =>
            crm.PluginTraceLog.Where(l => l.TypeName == typeof(ContactRefuseInPostOp).FullName).ToList();

        // Registered on CreateMultiple and UpdateMultiple of contacts, in one stage.
        private int BulkStepRuns() =>
            crm.PluginTraceLog.Count(l => l.TypeName == typeof(SetCityOnCreateUpdateMultiple).FullName);

        [Theory]
        [MemberData(nameof(BulkRequests))]
        public void TestEveryStepOfARecordRunsOnce(string bulk, Func<Guid, Guid, OrganizationRequest> request, string[] messages)
        {
            admin.Execute(OnTwoContacts(request));

            Assert.Equal(messages.SelectMany(m => stages.Select(s => $"{bulk}: {m}")), Runs().Select(l => $"{bulk}: {l.MessageName}"));
        }

        [Fact]
        public void TestStepOfTheBulkMessageRunsOnceForAllRecords()
        {
            var ids = ((CreateMultipleResponse)admin.Execute(new CreateMultipleRequest
            {
                Targets = Contacts(new Contact { FirstName = "1" }, new Contact { FirstName = "2" })
            })).Ids;

            Assert.Equal(1, BulkStepRuns());
            // What it and the step of the single message put into the records is written.
            Assert.All(ids, id => Assert.Equal("Copenhagen", Contact.Retrieve(admin, id).Address2_City));
            Assert.All(ids, id => Assert.Equal("Denmark", Contact.Retrieve(admin, id).Address2_Country));
        }

        [Fact]
        public void TestStepOfTheBulkMessageRunsForASingleRecord()
        {
            var id = admin.Create(new Contact { FirstName = "Single" });
            Assert.Equal(1, BulkStepRuns());

            admin.Execute(new UpsertMultipleRequest { Targets = Contacts(new Contact(id) { FirstName = "Changed" }, new Contact(Guid.NewGuid()) { FirstName = "New" }) });
            Assert.Equal(3, BulkStepRuns());
        }

        [Theory]
        [MemberData(nameof(BulkRequests))]
        public void TestRecordsOfABulkRequestSentByAPluginRunOneLevelDeeper(string bulk, Func<Guid, Guid, OrganizationRequest> request, string[] messages)
        {
            var inner = OnTwoContacts(request);

            admin.Execute(new OrganizationRequest("new_SendRequest") { ["Request"] = inner });

            Assert.Equal(messages.Distinct().Select(m => $"{bulk}: {m} at 2"), Runs().Select(l => $"{bulk}: {l.MessageName} at {l.Depth}").Distinct());
        }

        [Theory]
        [MemberData(nameof(BulkRequests))]
        public void TestRecordsOfABulkRequestSentFromOutsideRunAtTheFirstLevel(string bulk, Func<Guid, Guid, OrganizationRequest> request, string[] messages)
        {
            admin.Execute(OnTwoContacts(request));

            Assert.Equal(messages.Distinct().Select(m => $"{bulk}: {m} at 1"), Runs().Select(l => $"{bulk}: {l.MessageName} at {l.Depth}").Distinct());
        }
    }
}
