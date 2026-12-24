using DG.Tools.XrmMockup;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.ServiceModel;
using Xunit;
using HeldPrivilege = DG.Tools.XrmMockup.RolePrivilege;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// The question whether a user holds a privilege, answered from the user's roles and the privilege catalog of
    /// the metadata.
    /// </summary>
    public class TestRetrieveUserPrivilegeByPrivilegeId : IClassFixture<XrmMockupFixture>, IDisposable
    {
        private static readonly Guid bypassCustomBusinessLogic = new Guid("0ea552b0-a491-4470-9a1b-82068deccf66");
        private static readonly Guid writeAccount = new Guid("11111111-0000-0000-0000-000000000001");
        private static readonly Guid shareAccount = new Guid("11111111-0000-0000-0000-000000000002");

        private readonly string metadataDirectory = Path.Combine(Path.GetTempPath(), "XrmMockupCatalog-" + Guid.NewGuid().ToString("N"));
        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;
        private readonly Guid roleId;

        public TestRetrieveUserPrivilegeByPrivilegeId(XrmMockupFixture fixture)
        {
            Directory.CreateDirectory(metadataDirectory);
            WriteCatalog(new PrivilegeCatalog
            {
                Privileges = new List<MetaPrivilege>
                {
                    new MetaPrivilege { Name = "prvBypassCustomBusinessLogic", PrivilegeId = bypassCustomBusinessLogic, Tables = new List<string>() },
                    new MetaPrivilege { Name = "prvWriteAccount", PrivilegeId = writeAccount, AccessRight = AccessRights.WriteAccess, Tables = new List<string> { "account" } },
                    new MetaPrivilege { Name = "prvShareAccount", PrivilegeId = shareAccount, AccessRight = AccessRights.ShareAccess, Tables = new List<string> { "account" } },
                },
                CustomApis = new List<MetaCustomApi>()
            });

            // The metadata of the shared settings, with a directory of its own for the catalog.
            crm = XrmMockup365.GetInstance(XrmMockup365.GetInstance(fixture.Settings),
                SettingsVariant.Of(fixture.Settings, s => s.MetadataDirectoryPath = metadataDirectory));
            admin = crm.GetAdminService();

            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = "Bypass and write accounts";
            role.Privileges = new Dictionary<string, Dictionary<AccessRights, HeldPrivilege>>
            {
                ["account"] = new Dictionary<AccessRights, HeldPrivilege>
                {
                    [AccessRights.WriteAccess] = new HeldPrivilege { AccessRight = AccessRights.WriteAccess, PrivilegeDepth = PrivilegeDepth.Local }
                }
            };
            role.GlobalPrivileges = new Dictionary<string, HeldPrivilege>
            {
                ["prvBypassCustomBusinessLogic"] = new HeldPrivilege { PrivilegeDepth = PrivilegeDepth.Global }
            };
            crm.AddSecurityRole(role);
            roleId = role.RoleId;
        }

        public void Dispose() => Directory.Delete(metadataDirectory, true);

        private void WriteCatalog(PrivilegeCatalog catalog)
        {
            using (var stream = File.Create(Path.Combine(metadataDirectory, "PrivilegeCatalog.xml")))
                new DataContractSerializer(typeof(PrivilegeCatalog)).WriteObject(stream, catalog);
        }

        private Microsoft.Crm.Sdk.Messages.RolePrivilege[] Ask(Guid userId, Guid privilegeId) =>
            ((RetrieveUserPrivilegeByPrivilegeIdResponse)admin.Execute(new RetrieveUserPrivilegeByPrivilegeIdRequest
            {
                UserId = userId,
                PrivilegeId = privilegeId
            })).RolePrivileges;

        [Fact]
        public void TestPrivilegeOfAnOwnRoleIsReturned()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit, roleId);

            var held = Assert.Single(Ask(user.Id, bypassCustomBusinessLogic));

            Assert.Equal(bypassCustomBusinessLogic, held.PrivilegeId);
            Assert.Equal("prvBypassCustomBusinessLogic", held.PrivilegeName);
            Assert.Equal(PrivilegeDepth.Global, held.Depth);
        }

        [Fact]
        public void TestPrivilegeOfATeamRoleIsReturned()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit);
            var team = crm.CreateTeam(admin, crm.RootBusinessUnit, roleId);
            admin.Execute(new AddMembersTeamRequest { TeamId = team.Id, MemberIds = new[] { user.Id } });

            Assert.Single(Ask(user.Id, bypassCustomBusinessLogic));
        }

        [Fact]
        public void TestPrivilegeOnATableIsReturnedWithItsDepth()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit, roleId);

            Assert.Equal(PrivilegeDepth.Local, Assert.Single(Ask(user.Id, writeAccount)).Depth);
            Assert.Empty(Ask(user.Id, shareAccount));
        }

        [Fact]
        public void TestUserWithoutThePrivilegeGetsNone()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit);

            Assert.Empty(Ask(user.Id, bypassCustomBusinessLogic));
        }

        [Fact]
        public void TestAdminHoldsEveryPrivilege()
        {
            Assert.Equal(PrivilegeDepth.Global, Assert.Single(Ask(crm.AdminUser.Id, bypassCustomBusinessLogic)).Depth);
        }

        [Fact]
        public void TestUnknownPrivilegeOrUserIsRefused()
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit, roleId);

            Assert.Throws<FaultException>(() => Ask(user.Id, Guid.NewGuid()));
            Assert.Throws<FaultException>(() => Ask(Guid.NewGuid(), bypassCustomBusinessLogic));
        }

        [Fact]
        public void TestMetadataWithoutACatalogIsNamed()
        {
            File.Delete(Path.Combine(metadataDirectory, "PrivilegeCatalog.xml"));

            var error = Assert.Throws<MockupException>(() => Ask(crm.AdminUser.Id, bypassCustomBusinessLogic));

            Assert.Contains("PrivilegeCatalog.xml", error.Message);
        }
    }
}
