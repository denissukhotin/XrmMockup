using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using System.ServiceModel;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.OwnerReadPrivilegeCheckOnCreate: the owner of a new record, who need not be its creator,
    /// needs the Read privilege on the table, through a role of their own or at organization level through a team.
    /// </summary>
    public class TestOwnerReadPrivilegeCheckOnCreate : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings checkSettings;

        private readonly XrmMockupFixture fixture;

        private XrmMockup365 crm;
        private IOrganizationService admin;
        private Guid createRole;
        private Guid readOwnRole;
        private Guid readBusinessUnitRole;
        private Guid readAllRole;

        public TestOwnerReadPrivilegeCheckOnCreate(XrmMockupFixture fixture)
        {
            this.fixture = fixture;
            lock (settingsLock)
            {
                if (checkSettings == null)
                    checkSettings = SettingsVariant.Of(fixture.Settings, s => s.OwnerReadPrivilegeCheckOnCreate = true);
            }
        }

        private void Start(XrmMockupSettings settings)
        {
            crm = XrmMockup365.GetInstance(settings);
            crm.DisableRegisteredPlugins(true); // The plugins on accounts need rights of their own.
            admin = crm.GetAdminService();
            createRole = AddRole("Create accounts", AccessRights.CreateAccess, PrivilegeDepth.Global);
            readOwnRole = AddRole("Read own accounts", AccessRights.ReadAccess, PrivilegeDepth.Basic);
            readBusinessUnitRole = AddRole("Read accounts of the business unit", AccessRights.ReadAccess, PrivilegeDepth.Local);
            readAllRole = AddRole("Read all accounts", AccessRights.ReadAccess, PrivilegeDepth.Global);
        }

        private Guid AddRole(string name, AccessRights right, PrivilegeDepth depth)
        {
            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = name;
            role.Privileges["account"] = new[] { right }.ToDictionary(r => r, r =>
                new DG.Tools.XrmMockup.RolePrivilege { AccessRight = r, PrivilegeDepth = depth });
            crm.AddSecurityRole(role);
            return crm.GetSecurityRole(name).RoleId;
        }

        private EntityReference User(params Guid[] roles) => crm.CreateUser(admin, crm.RootBusinessUnit, roles).ToEntityReference();

        private EntityReference TeamOf(EntityReference user, Guid role)
        {
            var team = crm.CreateTeam(admin, crm.RootBusinessUnit, role).ToEntityReference();
            crm.AddUsersToTeam(team, user);
            return team;
        }

        private EntityReference CreateAccount(EntityReference creator, EntityReference owner = null)
        {
            var account = new Account { Name = "New" };
            if (owner != null) account.OwnerId = owner;
            var id = crm.CreateOrganizationService(creator.Id).Create(account);
            return admin.Retrieve(Account.EntityLogicalName, id, new ColumnSet("ownerid")).GetAttributeValue<EntityReference>("ownerid");
        }

        private void AssertRefused(EntityReference creator, EntityReference owner = null)
        {
            var error = Assert.Throws<FaultException<OrganizationServiceFault>>(() => CreateAccount(creator, owner));

            Assert.StartsWith("Read Privilege Check For Owner failed", error.Message);
            Assert.Contains((owner ?? creator).Id.ToString(), error.Message);
            Assert.Contains("prvReadAccount", error.Message);
            Assert.Equal(-2147220960, error.Detail.ErrorCode);
            Assert.Empty(admin.RetrieveMultiple(new QueryExpression(Account.EntityLogicalName)).Entities);
        }

        [Fact]
        public void TestCreatorWhoReadsOnlyThroughATeamCannotOwnTheRecord()
        {
            Start(checkSettings);
            var creator = User(createRole);
            TeamOf(creator, readBusinessUnitRole);

            AssertRefused(creator);
        }

        [Fact]
        public void TestCreatorWithoutReadMayCreateForAnOwnerWithRead()
        {
            Start(checkSettings);
            var owner = User(readOwnRole);

            Assert.Equal(owner.Id, CreateAccount(User(createRole), owner).Id);
        }

        [Fact]
        public void TestCreatorWithReadCannotCreateForAnOwnerWhoReadsOnlyThroughATeam()
        {
            Start(checkSettings);
            var owner = User();
            TeamOf(owner, readBusinessUnitRole);

            AssertRefused(User(createRole, readAllRole), owner);
        }

        [Fact]
        public void TestReadThroughATeamCountsAtOrganizationLevel()
        {
            Start(checkSettings);
            var creator = User(createRole);
            TeamOf(creator, readAllRole);

            Assert.Equal(creator.Id, CreateAccount(creator).Id);
        }

        [Fact]
        public void TestReadOfAnOwningTeamIsTheReadOfItsOwnRole()
        {
            Start(checkSettings);
            var creator = User(createRole);
            var team = TeamOf(creator, readBusinessUnitRole);

            Assert.Equal(team.Id, CreateAccount(creator, team).Id);
        }

        [Fact]
        public void TestWithoutTheSettingReadThroughATeamIsEnough()
        {
            Start(fixture.Settings);
            var creator = User(createRole);
            TeamOf(creator, readBusinessUnitRole);

            Assert.False(new XrmMockupSettings().OwnerReadPrivilegeCheckOnCreate);
            Assert.Equal(creator.Id, CreateAccount(creator).Id);
        }
    }
}
