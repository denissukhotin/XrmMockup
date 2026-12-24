using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceModel;
using Xunit;
using ExecutionMode = XrmPluginCore.Enums.ExecutionMode;
using HeldPrivilege = DG.Tools.XrmMockup.RolePrivilege;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.EnableCustomLogicBypass: the optional parameters that skip custom plugins and workflows.
    /// </summary>
    public class TestCustomLogicBypass : IClassFixture<XrmMockupFixture>
    {
        private const string BypassLogic = "BypassBusinessLogicExecution";
        private const string BypassPlugins = "BypassCustomPluginExecution";

        private static readonly object settingsLock = new object();
        private static XrmMockupSettings bypassSettings;
        private static XrmMockupSettings withoutTheSetting;

        // A synchronous and an asynchronous step on every write to a contact. Their runs are read from the trace log.
        private static readonly MetaPlugin[] contactSteps =
            (from message in new[] { "Create", "Update", "Delete" }
             from mode in new[] { ExecutionMode.Synchronous, ExecutionMode.Asynchronous }
             select new MetaPlugin
             {
                 PluginTypeAssemblyName = "TestPluginAssembly365",
                 AssemblyName = typeof(ContactRefuseInPostOp).FullName,
                 MessageName = message,
                 PrimaryEntity = "contact",
                 Rank = 100,
                 Stage = 40,
                 Mode = (int)mode
             }).ToArray();

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestCustomLogicBypass(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (bypassSettings == null)
                {
                    withoutTheSetting = SettingsVariant.Of(fixture.Settings, s =>
                        s.IPluginMetadata = s.IPluginMetadata.Concat(contactSteps).ToArray());
                    bypassSettings = SettingsVariant.Of(withoutTheSetting, s =>
                    {
                        s.CustomApiPlugins = new[] { Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)) };
                        s.EnableCustomLogicBypass = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(bypassSettings);
            admin = crm.GetAdminService();
        }

        private static OrganizationRequest With(OrganizationRequest request, string parameter, object value)
        {
            request.Parameters[parameter] = value;
            return request;
        }

        private static int Runs(XrmMockup365 crm, ExecutionMode mode) =>
            crm.PluginTraceLog.Count(l => l.TypeName == typeof(ContactRefuseInPostOp).FullName && l.Mode == mode);

        private IOrganizationService UserHolding(params string[] globalPrivileges)
        {
            var role = crm.CloneSecurityRole("System Administrator");
            role.Name = "Holding " + string.Join(", ", globalPrivileges);
            role.RoleTemplateId = Guid.Empty;
            role.GlobalPrivileges = globalPrivileges.ToDictionary(p => p, p => new HeldPrivilege { PrivilegeDepth = PrivilegeDepth.Global });
            crm.AddSecurityRole(role);
            return crm.CreateOrganizationService(crm.CreateUser(admin, crm.RootBusinessUnit, role.RoleId).Id);
        }

        [Theory]
        [InlineData(BypassLogic, "CustomSync", 0, 1)]
        [InlineData(BypassLogic, "CustomAsync", 1, 0)]
        [InlineData(BypassLogic, "CustomSync,CustomAsync", 0, 0)]
        [InlineData(BypassPlugins, true, 0, 1)]
        [InlineData(BypassPlugins, false, 1, 1)]
        public void TestParameterSkipsTheKindOfPluginsItNames(string parameter, object value, int syncRuns, int asyncRuns)
        {
            admin.Execute(With(new CreateRequest { Target = new Contact { FirstName = "Bypass" } }, parameter, value));

            Assert.Equal(syncRuns, Runs(crm, ExecutionMode.Synchronous));
            Assert.Equal(asyncRuns, Runs(crm, ExecutionMode.Asynchronous));
        }

        public static IEnumerable<object[]> Writes()
        {
            object[] Write(string name, Func<Contact, OrganizationRequest> request) => new object[] { name, request };
            EntityCollection Contacts(params Entity[] contacts) => new EntityCollection(contacts) { EntityName = Contact.EntityLogicalName };

            yield return Write("Create", existing => new CreateRequest { Target = new Contact { FirstName = "New" } });
            yield return Write("Update", existing => new UpdateRequest { Target = new Contact(existing.Id) { FirstName = "Changed" } });
            yield return Write("Delete", existing => new DeleteRequest { Target = existing.ToEntityReference() });
            yield return Write("Upsert new", existing => new UpsertRequest { Target = new Contact(Guid.NewGuid()) { FirstName = "New" } });
            yield return Write("Upsert existing", existing => new UpsertRequest { Target = new Contact(existing.Id) { FirstName = "Changed" } });
            yield return Write("SetState", existing => new SetStateRequest { EntityMoniker = existing.ToEntityReference(), State = new OptionSetValue(1), Status = new OptionSetValue(2) });
            yield return Write("CreateMultiple", existing => new CreateMultipleRequest { Targets = Contacts(new Contact { FirstName = "New" }) });
            yield return Write("UpdateMultiple", existing => new UpdateMultipleRequest { Targets = Contacts(new Contact(existing.Id) { FirstName = "Changed" }) });
            yield return Write("UpsertMultiple", existing => new UpsertMultipleRequest { Targets = Contacts(new Contact(existing.Id) { FirstName = "Changed" }, new Contact(Guid.NewGuid()) { FirstName = "New" }) });
            yield return Write("DeleteMultiple", existing => new DeleteMultipleRequest { Targets = new EntityReferenceCollection { existing.ToEntityReference() } });
        }

        [Theory]
        [MemberData(nameof(Writes))]
        public void TestEveryWriteCanSkipThePlugins(string write, Func<Contact, OrganizationRequest> request)
        {
            var existing = new Contact(admin.Create(new Contact { FirstName = "Existing" }));

            crm.ClearPluginTraceLog();
            admin.Execute(With(request(existing), BypassLogic, "CustomSync,CustomAsync"));
            Assert.True(crm.PluginTraceLog.Count == 0, $"{write} ran {string.Join(", ", crm.PluginTraceLog.Select(l => l.TypeName))}");
        }

        [Theory]
        [InlineData(BypassLogic, "CustomSync", "prvBypassCustomBusinessLogic")]
        [InlineData(BypassPlugins, true, "prvBypassCustomPlugins")]
        public void TestHolderOfThePrivilegeMaySkip(string parameter, object value, string privilege)
        {
            UserHolding(privilege).Execute(With(new CreateRequest { Target = new Contact { FirstName = "Bypass" } }, parameter, value));

            Assert.Equal(0, Runs(crm, ExecutionMode.Synchronous));
        }

        [Theory]
        [InlineData(BypassLogic, "CustomSync", "prvBypassCustomBusinessLogic", "prvBypassCustomPlugins")]
        [InlineData(BypassLogic, "CustomAsync", "prvBypassCustomBusinessLogic", "prvBypassCustomPlugins")]
        [InlineData(BypassPlugins, true, "prvBypassCustomPlugins", "prvBypassCustomBusinessLogic")]
        public void TestUpdateOfAUserWithoutThePrivilegeIsRefused(string parameter, object value, string needed, string held)
        {
            var user = UserHolding(held);
            var id = admin.Create(new Contact { FirstName = "Kept" });

            var error = Assert.Throws<FaultException>(() =>
                user.Execute(With(new UpdateRequest { Target = new Contact(id) { FirstName = "Changed" } }, parameter, value)));

            Assert.Contains(needed, error.Message);
            Assert.Equal("Kept", Contact.Retrieve(admin, id).FirstName);
        }

        [Fact]
        public void TestUserWithoutThePrivilegeStillWritesWithThePlugins()
        {
            UserHolding().Execute(With(new CreateRequest { Target = new Contact { FirstName = "Plain" } }, BypassPlugins, false));

            Assert.Equal(1, Runs(crm, ExecutionMode.Synchronous));
        }

        [Fact]
        public void TestRealTimeWorkflowIsSkippedWithTheSynchronousPlugins()
        {
            crm.DisableRegisteredPlugins(true);
            crm.AddWorkflow(Path.Combine("../../..", "Metadata", "Workflows", "TestSyncAsyncWorkflows", "Test1", "Test1WorkflowSync1.xml"));
            var id = admin.Create(new Account { Name = "Test" });

            admin.Execute(With(new UpdateRequest { Target = new Account(id) { EMailAddress1 = "trigger@valid.dk" } }, BypassLogic, "CustomSync"));
            Assert.Equal("Test", Account.Retrieve(admin, id).Name);

            admin.Update(new Account(id) { EMailAddress1 = "again@valid.dk" });
            Assert.Equal("TestSync1", Account.Retrieve(admin, id).Name);
        }

        [Fact]
        public void TestPluginMaySkipThePluginsOfItsOwnWrite()
        {
            var create = With(new CreateRequest { Target = new Contact { FirstName = "Inner" } }, BypassLogic, "CustomSync");

            admin.Execute(new OrganizationRequest("new_SendRequest") { ["Request"] = create });

            Assert.Equal(0, Runs(crm, ExecutionMode.Synchronous));
        }

        [Fact]
        public void TestWritesOfAPluginAreNotSkippedWithTheRequestThatStartedIt()
        {
            var api = new OrganizationRequest("new_SendRequest") { ["Request"] = new CreateRequest { Target = new Contact { FirstName = "Inner" } } };

            admin.Execute(With(api, BypassLogic, "CustomSync"));

            Assert.Equal(1, Runs(crm, ExecutionMode.Synchronous));
        }

        [Fact]
        public void TestSkippingSingleStepsIsNotSupported()
        {
            Assert.Throws<NotImplementedException>(() => admin.Execute(
                With(new CreateRequest { Target = new Contact { FirstName = "Bypass" } }, "BypassBusinessLogicExecutionStepIds", Guid.NewGuid().ToString())));
        }

        [Fact]
        public void TestWithoutTheSettingTheParametersAreIgnored()
        {
            var ignoring = XrmMockup365.GetInstance(withoutTheSetting);

            ignoring.GetAdminService().Execute(With(new CreateRequest { Target = new Contact { FirstName = "Bypass" } }, BypassLogic, "CustomSync,CustomAsync"));

            Assert.Equal(1, Runs(ignoring, ExecutionMode.Synchronous));
            Assert.Equal(1, Runs(ignoring, ExecutionMode.Asynchronous));
        }
    }
}
