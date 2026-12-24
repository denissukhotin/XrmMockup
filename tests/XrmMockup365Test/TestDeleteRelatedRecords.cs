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
                            .Concat(new[] { 10, 20, 40 }.Select(stage => Step(typeof(ContextTracePlugin), "Update", "ctx_parent", stage)))
                            .Concat(new[] { Step(typeof(RefuseLockedRecordPlugin), "Update", "ctx_parent", 20, "ctx_contactid") })
                            .ToArray();
                        s.CustomApiPlugins = new[] { Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)) };
                        s.RollbackFailedRequests = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(relatedSettings);
            admin = crm.GetAdminService();
        }

        private static MetaPlugin Step(Type plugin, string message, string table, int stage, string filter = null) => new MetaPlugin
        {
            PluginTypeAssemblyName = "TestPluginAssembly365",
            AssemblyName = plugin.FullName,
            MessageName = message,
            PrimaryEntity = table,
            Rank = 1,
            Stage = stage,
            FilteredAttributes = filter,
            Images = new List<MetaImage> { new MetaImage { Name = "PreImage", EntityAlias = "PreImage", ImageType = 0 } },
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

        private Guid CreateLinkedTo(Guid contact, string name) =>
            admin.Create(new ctx_parent { ctx_Name = name, ctx_ContactId = new EntityReference("contact", contact) });

        private Guid? LinkOf(Guid parent) =>
            admin.Retrieve("ctx_parent", parent, new ColumnSet("ctx_contactid")).GetAttributeValue<EntityReference>("ctx_contactid")?.Id;

        [Theory]
        [InlineData(false, 1)]
        [InlineData(true, 2)]
        public void TestClearingALinkRunsTheUpdatePluginsOfTheLinkingRecord(bool sentByAPlugin, int depth)
        {
            var contact = admin.Create(new Contact { FirstName = "Deleted" });
            var linking = CreateLinkedTo(contact, "Linking");
            var other = CreateLinkedTo(admin.Create(new Contact { FirstName = "Kept" }), "Other");
            var delete = new DeleteRequest { Target = new EntityReference("contact", contact) };

            admin.Execute(sentByAPlugin ? new OrganizationRequest("new_SendRequest") { ["Request"] = delete } : delete);

            Assert.False(Exists("contact", contact));
            Assert.Null(LinkOf(linking));
            Assert.NotNull(LinkOf(other));
            Assert.Equal(3, Runs("ctx_parent").Count);
            Assert.All(Runs("ctx_parent"), run =>
            {
                Assert.Equal("Update", run.MessageName);
                Assert.Equal(depth, run.Depth);
                Assert.Contains("Target ctx_contactid: empty", run.MessageBlock);
                Assert.Contains($"Parent: Delete contact {contact}", run.MessageBlock);
            });
            // Nothing else is part of the change before it is written.
            Assert.Equal(new[] { "Target ctx_contactid: empty", $"Target ctx_parentid: {linking}" },
                Runs("ctx_parent")[0].MessageBlock.Where(line => line.StartsWith("Target")));
        }

        [Fact]
        public void TestADeleteIsRefusedWhenClearingALinkIsRefused()
        {
            var contact = admin.Create(new Contact { FirstName = "Kept" });
            var task = admin.Create(new Task { Subject = "Deleted with it", RegardingObjectId = new EntityReference("contact", contact) });
            var open = CreateLinkedTo(contact, "Open");
            var locked = CreateLinkedTo(contact, "Locked");

            var refusal = Assert.Throws<InvalidPluginExecutionException>(() => admin.Delete("contact", contact));

            Assert.Equal("The record is locked.", refusal.Message);
            Assert.True(Exists("contact", contact));
            Assert.True(Exists("task", task));
            Assert.Equal(contact, LinkOf(open));
            Assert.Equal(contact, LinkOf(locked));
        }

        [Fact]
        public void TestALinkIsClearedForAUserWithoutAccessToTheLinkingRecord()
        {
            var role = crm.CloneSecurityRole("System Administrator");
            role.Name = "No access to ctx_parent";
            role.Privileges.Remove("ctx_parent");
            crm.AddSecurityRole(role);
            var user = crm.CreateUser(admin, crm.RootBusinessUnit, role.RoleId);
            var contact = admin.Create(new Contact { FirstName = "Deleted" });
            var linking = CreateLinkedTo(contact, "Linking");

            crm.CreateOrganizationService(user.Id).Delete("contact", contact);

            Assert.Null(LinkOf(linking));
            var changedBy = admin.Retrieve("ctx_parent", linking, new ColumnSet("modifiedby")).GetAttributeValue<EntityReference>("modifiedby");
            Assert.Equal(user.Id, changedBy.Id);
        }
    }
}
