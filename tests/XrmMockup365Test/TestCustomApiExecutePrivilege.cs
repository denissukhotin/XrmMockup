using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.ServiceModel;
using Xunit;
using HeldPrivilege = DG.Tools.XrmMockup.RolePrivilege;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// A Custom API whose Execute Privilege Name is set is refused to a user who does not hold that privilege. The
    /// name comes from the privilege catalog of the metadata.
    /// </summary>
    public class TestCustomApiExecutePrivilege : IClassFixture<XrmMockupFixture>, IDisposable
    {
        private readonly string metadataDirectory = Path.Combine(Path.GetTempPath(), "XrmMockupCatalog-" + Guid.NewGuid().ToString("N"));
        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestCustomApiExecutePrivilege(XrmMockupFixture fixture)
        {
            Directory.CreateDirectory(metadataDirectory);
            using (var stream = File.Create(Path.Combine(metadataDirectory, "PrivilegeCatalog.xml")))
                new DataContractSerializer(typeof(PrivilegeCatalog)).WriteObject(stream, new PrivilegeCatalog
                {
                    Privileges = new List<MetaPrivilege>
                    {
                        new MetaPrivilege { Name = "prvBypassCustomBusinessLogic", PrivilegeId = Guid.NewGuid(), Tables = new List<string>() },
                        new MetaPrivilege { Name = "prvWriteAccount", PrivilegeId = Guid.NewGuid(), AccessRight = AccessRights.WriteAccess, Tables = new List<string> { "account" } },
                    },
                    CustomApis = new List<MetaCustomApi>
                    {
                        new MetaCustomApi { UniqueName = "new_NeedsWrite", ExecutePrivilegeName = "prvWriteAccount" },
                        new MetaCustomApi { UniqueName = "dg_CreateAccount", ExecutePrivilegeName = "prvWriteAccount" },
                        new MetaCustomApi { UniqueName = "new_NeedsGlobal", ExecutePrivilegeName = "prvBypassCustomBusinessLogic" },
                        new MetaCustomApi { UniqueName = "new_Open" },
                    }
                });

            // The metadata of the shared settings, with a directory of its own for the catalog.
            crm = XrmMockup365.GetInstance(XrmMockup365.GetInstance(fixture.Settings), SettingsVariant.Of(fixture.Settings, s =>
            {
                s.MetadataDirectoryPath = metadataDirectory;
                s.CustomApiPlugins = new[] { "new_NeedsWrite", "new_NeedsGlobal", "new_Open", "new_NotInTheCatalog" }
                    .Select(name => Tuple.Create(name, typeof(PlainCustomApiPlugin))).ToArray();
            }));
            admin = crm.GetAdminService();
        }

        public void Dispose() => Directory.Delete(metadataDirectory, true);

        private Guid RoleWith(PrivilegeDepth? writeAccounts, bool bypass)
        {
            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = "Role of " + nameof(TestCustomApiExecutePrivilege);
            role.Privileges = new Dictionary<string, Dictionary<AccessRights, HeldPrivilege>>
            {
                ["account"] = new Dictionary<AccessRights, HeldPrivilege>
                {
                    [AccessRights.ReadAccess] = new HeldPrivilege { AccessRight = AccessRights.ReadAccess, PrivilegeDepth = PrivilegeDepth.Global }
                }
            };
            if (writeAccounts != null)
                role.Privileges["account"][AccessRights.WriteAccess] =
                    new HeldPrivilege { AccessRight = AccessRights.WriteAccess, PrivilegeDepth = writeAccounts.Value };
            role.GlobalPrivileges = new Dictionary<string, HeldPrivilege>();
            if (bypass)
                role.GlobalPrivileges["prvBypassCustomBusinessLogic"] = new HeldPrivilege { PrivilegeDepth = PrivilegeDepth.Global };
            crm.AddSecurityRole(role);
            return role.RoleId;
        }

        private IOrganizationService UserWith(PrivilegeDepth? writeAccounts = null, bool bypass = false) =>
            crm.CreateOrganizationService(crm.CreateUser(admin, crm.RootBusinessUnit, RoleWith(writeAccounts, bypass)).Id);

        private static object Call(IOrganizationService user, string api) =>
            user.Execute(new OrganizationRequest(api) { ["Text"] = "hello" }).Results["Echo"];

        [Fact]
        public void TestUserWithoutTheTablePrivilegeIsRefused()
        {
            var error = Assert.Throws<FaultException<OrganizationServiceFault>>(() => Call(UserWith(), "new_NeedsWrite"));

            Assert.Contains("is missing prvWriteAccount privilege", error.Message);
            Assert.Equal(-2147220960, error.Detail.ErrorCode);
        }

        [Fact]
        public void TestApiOfABaseTypeIsRefusedToo()
        {
            var error = Assert.Throws<FaultException<OrganizationServiceFault>>(() =>
                UserWith().Execute(new OrganizationRequest("dg_CreateAccount") { ["Name"] = "Not created" }));

            Assert.Contains("is missing prvWriteAccount privilege", error.Message);
        }

        [Fact]
        public void TestTablePrivilegeAtUserLevelIsEnough()
        {
            Assert.Equal("hello", Call(UserWith(PrivilegeDepth.Basic), "new_NeedsWrite"));
        }

        [Fact]
        public void TestTablePrivilegeThroughATeamIsEnough()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit, RoleWith(null, false));
            var team = crm.CreateTeam(admin, crm.RootBusinessUnit, RoleWith(PrivilegeDepth.Local, false));
            crm.AddUsersToTeam(team.ToEntityReference(), user.ToEntityReference());

            Assert.Equal("hello", Call(crm.CreateOrganizationService(user.Id), "new_NeedsWrite"));
        }

        [Fact]
        public void TestPrivilegeWithoutATableIsChecked()
        {
            var error = Assert.ThrowsAny<FaultException>(() => Call(UserWith(PrivilegeDepth.Global), "new_NeedsGlobal"));

            Assert.Contains("is missing prvBypassCustomBusinessLogic privilege", error.Message);
            Assert.Equal("hello", Call(UserWith(bypass: true), "new_NeedsGlobal"));
        }

        [Theory]
        [InlineData("new_Open")]
        [InlineData("new_NotInTheCatalog")]
        public void TestApiWithoutAnExecutePrivilegeIsOpenToEveryone(string api)
        {
            Assert.Equal("hello", Call(UserWith(), api));
        }

        [Fact]
        public void TestAdminIsNotRefused()
        {
            Assert.Equal("hello", Call(admin, "new_NeedsWrite"));
            Assert.Equal("hello", Call(admin, "new_NeedsGlobal"));
        }

        [Fact]
        public void TestWithoutACatalogNothingIsChecked()
        {
            File.Delete(Path.Combine(metadataDirectory, "PrivilegeCatalog.xml"));

            Assert.Equal("hello", Call(UserWith(), "new_NeedsWrite"));
        }
    }
}
