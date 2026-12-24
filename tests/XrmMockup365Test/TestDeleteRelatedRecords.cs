using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Task = DG.XrmFramework.BusinessDomain.ServiceContext.Task;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// What the delete of a record does to the records that point to it, and what their plugins see of it.
    /// </summary>
    public class TestDeleteRelatedRecords : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings relatedSettings;

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestDeleteRelatedRecords(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (relatedSettings == null)
                {
                    relatedSettings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.IPluginMetadata = s.IPluginMetadata
                            .Concat(new[] { 10, 20, 40 }.Select(stage => Step(typeof(ContextTracePlugin), "Delete", "contact", stage)))
                            .Concat(new[] { Step(typeof(ContextTracePlugin), "Delete", "task", 20) })
                            .ToArray();
                        s.CustomApiPlugins = new[] { Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)) };
                        s.RollbackFailedRequests = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(relatedSettings);
            admin = crm.GetAdminService();
        }

        private static MetaPlugin Step(Type plugin, string message, string table, int stage) => new MetaPlugin
        {
            PluginTypeAssemblyName = "TestPluginAssembly365",
            AssemblyName = plugin.FullName,
            MessageName = message,
            PrimaryEntity = table,
            Rank = 1,
            Stage = stage,
        };

        private List<PluginTraceLog> Runs(string table) =>
            crm.PluginTraceLog.Where(l => l.TypeName == typeof(ContextTracePlugin).FullName && l.PrimaryEntity == table).ToList();

        private bool Exists(string table, Guid id) =>
            admin.RetrieveMultiple(new QueryExpression(table)).Entities.Any(record => record.Id == id);

        [Fact]
        public void TestPluginsOfACascadedDeleteSeeTheDeleteOfTheParent()
        {
            var account = admin.Create(new Account { Name = "Parent" });
            var contact = admin.Create(new Contact { FirstName = "Child", ParentCustomerId = new EntityReference("account", account) });
            admin.Create(new Task { Subject = "Grandchild", RegardingObjectId = new EntityReference("contact", contact) });

            admin.Delete("account", account);

            Assert.Equal(3, Runs("contact").Count);
            Assert.All(Runs("contact"), run => Assert.Contains($"Parent: Delete account {account}", run.MessageBlock));
            var grandchild = Assert.Single(Runs("task"));
            Assert.Contains($"Parent: Delete contact {contact}", grandchild.MessageBlock);
            Assert.Contains($"Parent: Delete account {account}", grandchild.MessageBlock);
        }

        [Fact]
        public void TestPluginsOfARecordDeletedAloneSeeNoOtherDelete()
        {
            var account = admin.Create(new Account { Name = "Parent" });
            var contact = admin.Create(new Contact { FirstName = "Child", ParentCustomerId = new EntityReference("account", account) });

            admin.Delete("contact", contact);

            Assert.Equal(3, Runs("contact").Count);
            Assert.All(Runs("contact"), run => Assert.DoesNotContain(run.MessageBlock, line => line.Contains("account")));
        }

        [Theory]
        [InlineData(false, 1)]
        [InlineData(true, 2)]
        public void TestPluginsOfACascadedDeleteRunAtTheDepthOfTheDelete(bool sentByAPlugin, int depth)
        {
            var account = admin.Create(new Account { Name = "Parent" });
            var contact = admin.Create(new Contact { FirstName = "Child", ParentCustomerId = new EntityReference("account", account) });
            admin.Create(new Task { Subject = "Grandchild", RegardingObjectId = new EntityReference("contact", contact) });
            var delete = new DeleteRequest { Target = new EntityReference("account", account) };

            admin.Execute(sentByAPlugin ? new OrganizationRequest("new_SendRequest") { ["Request"] = delete } : delete);

            Assert.Equal(new[] { depth }, Runs("contact").Concat(Runs("task")).Select(run => run.Depth).Distinct());
        }

        [Fact]
        public void TestADeleteThatTriggersNoPluginsTriggersNoneOnRelatedRecords()
        {
            var account = admin.Create(new Account { Name = "Parent" });
            var contact = admin.Create(new Contact { FirstName = "Child", ParentCustomerId = new EntityReference("account", account) });

            crm.GetAdminService(new MockupServiceSettings(false, true, MockupServiceSettings.Role.SDK)).Delete("account", account);

            Assert.False(Exists("contact", contact));
            Assert.Empty(Runs("contact"));
        }
    }
}
