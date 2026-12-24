using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.RecordOwnershipAcrossBusinessUnits (the Dataverse matrix data access structure): a record
    /// keeps the owning business unit it was given, and business-unit access levels look at that business unit.
    /// </summary>
    public class TestRecordOwnershipAcrossBusinessUnits : IClassFixture<XrmMockupFixture>
    {
        private const string LocalAccountRole = "LocalAccount";

        private static readonly object settingsLock = new object();
        private static XrmMockupSettings staysSettings;
        private static XrmMockupSettings movesSettings;

        private readonly XrmMockupFixture fixture;

        private XrmMockup365 crm;
        private IOrganizationService admin;
        private EntityReference businessUnitA;
        private EntityReference businessUnitB;
        private Guid localAccountRoleId;

        public TestRecordOwnershipAcrossBusinessUnits(XrmMockupFixture fixture)
        {
            this.fixture = fixture;
            lock (settingsLock)
            {
                if (staysSettings == null)
                {
                    staysSettings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.RecordOwnershipAcrossBusinessUnits = true;
                        s.AlwaysMoveRecordToOwnerBusinessUnit = false;
                    });
                    movesSettings = SettingsVariant.Of(fixture.Settings, s => s.RecordOwnershipAcrossBusinessUnits = true);
                }
            }
        }

        private void Start(XrmMockupSettings settings)
        {
            crm = XrmMockup365.GetInstance(settings);
            admin = crm.GetAdminService();

            // Business-unit (Local) access to accounts, but no Append To on business units: Dataverse does not ask
            // for it when the owning business unit is named.
            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = LocalAccountRole;
            role.Privileges["account"] = role.Privileges["account"].ToDictionary(p => p.Key, p =>
            {
                var privilege = p.Value.Clone();
                privilege.PrivilegeDepth = PrivilegeDepth.Local;
                return privilege;
            });
            role.Privileges["businessunit"] = new[] { AccessRights.ReadAccess }.ToDictionary(a => a, a =>
                new DG.Tools.XrmMockup.RolePrivilege
                {
                    AccessRight = a, PrivilegeDepth = PrivilegeDepth.Global,
                    CanBeBasic = true, CanBeLocal = true, CanBeDeep = true, CanBeGlobal = true,
                });
            crm.AddSecurityRole(role);
            localAccountRoleId = crm.GetSecurityRole(LocalAccountRole).RoleId;

            // After the role: a new business unit gets its own copy of every role that exists.
            businessUnitA = CreateBusinessUnit("Business Unit A");
            businessUnitB = CreateBusinessUnit("Business Unit B");
        }

        private EntityReference CreateBusinessUnit(string name)
        {
            var businessUnit = new BusinessUnit { ParentBusinessUnitId = crm.RootBusinessUnit, Name = name };
            return new EntityReference(BusinessUnit.EntityLogicalName, admin.Create(businessUnit));
        }

        private Entity CreateUser(EntityReference businessUnit, params Guid[] roles) => crm.CreateUser(admin, businessUnit, roles);

        private Guid CreateAccount(IOrganizationService service, string name, EntityReference businessUnit)
        {
            var account = new Account { Name = name };
            if (businessUnit != null)
                account["owningbusinessunit"] = businessUnit;
            return service.Create(account);
        }

        private Guid BusinessUnitOf(Guid accountId) =>
            admin.Retrieve(Account.EntityLogicalName, accountId, new ColumnSet("owningbusinessunit"))
                .GetAttributeValue<EntityReference>("owningbusinessunit").Id;

        [Fact]
        public void TestNamedBusinessUnitIsKeptOnCreate()
        {
            Start(staysSettings);

            var accountId = CreateAccount(admin, "In A", businessUnitA);

            Assert.Equal(businessUnitA.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestNamingABusinessUnitNeedsNoAppendToOnIt()
        {
            Start(staysSettings);
            var userInA = CreateUser(businessUnitA, localAccountRoleId);

            var accountId = CreateAccount(crm.CreateOrganizationService(userInA.Id), "In A, named by a user of A", businessUnitA);

            Assert.Equal(businessUnitA.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestWithoutNamedBusinessUnitRecordLiesInOwnersBusinessUnit()
        {
            Start(staysSettings);
            var userInA = CreateUser(businessUnitA, localAccountRoleId);

            var accountId = CreateAccount(crm.CreateOrganizationService(userInA.Id), "Created by a user of A", null);

            Assert.Equal(businessUnitA.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestWithoutTheSettingRecordLiesInOwnersBusinessUnit()
        {
            Start(fixture.Settings);

            var accountId = CreateAccount(admin, "Named A, classic ownership", businessUnitA);

            Assert.Equal(crm.RootBusinessUnit.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestNewOwnerLeavesRecordInItsBusinessUnitWhenRecordsDoNotAlwaysMove()
        {
            Start(staysSettings);
            var userInB = CreateUser(businessUnitB, localAccountRoleId);
            var accountId = CreateAccount(admin, "In A", businessUnitA);

            admin.Update(new Account(accountId) { OwnerId = userInB.ToEntityReference() });

            var account = admin.Retrieve(Account.EntityLogicalName, accountId, new ColumnSet("ownerid", "owningbusinessunit"));
            Assert.Equal(userInB.Id, account.GetAttributeValue<EntityReference>("ownerid").Id);
            Assert.Equal(businessUnitA.Id, account.GetAttributeValue<EntityReference>("owningbusinessunit").Id);
        }

        [Fact]
        public void TestNewOwnerMovesRecordToOwnersBusinessUnitByDefault()
        {
            Start(movesSettings);
            var userInB = CreateUser(businessUnitB, localAccountRoleId);
            var accountId = CreateAccount(admin, "In A", businessUnitA);

            admin.Update(new Account(accountId) { OwnerId = userInB.ToEntityReference() });

            Assert.Equal(businessUnitB.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestNewOwnerWithNamedBusinessUnitKeepsTheNamedOne()
        {
            Start(movesSettings);
            var userInB = CreateUser(businessUnitB, localAccountRoleId);
            var accountId = CreateAccount(admin, "In A", businessUnitA);

            var update = new Account(accountId) { OwnerId = userInB.ToEntityReference() };
            update["owningbusinessunit"] = businessUnitA;
            admin.Update(update);

            Assert.Equal(businessUnitA.Id, BusinessUnitOf(accountId));
        }

        [Fact]
        public void TestBusinessUnitAccessReachesRecordsOfTheBusinessUnitWhoeverOwnsThem()
        {
            Start(staysSettings);
            var userInA = crm.CreateOrganizationService(CreateUser(businessUnitA, localAccountRoleId).Id);
            // Both accounts are owned by the administrator, who sits in the root business unit.
            var inA = CreateAccount(admin, "In A", businessUnitA);
            var inB = CreateAccount(admin, "In B", businessUnitB);

            Assert.Equal("In A", userInA.Retrieve(Account.EntityLogicalName, inA, new ColumnSet("name")).GetAttributeValue<string>("name"));
            userInA.Update(new Account(inA) { Name = "In A, edited" });

            Assert.Throws<FaultException>(() => userInA.Retrieve(Account.EntityLogicalName, inB, new ColumnSet("name")));
            Assert.Throws<FaultException>(() => userInA.Update(new Account(inB) { Name = "In B, edited" }));
        }

        [Fact]
        public void TestWithoutTheSettingBusinessUnitAccessFollowsTheOwner()
        {
            Start(fixture.Settings);
            var userInA = CreateUser(businessUnitA, localAccountRoleId);
            var otherUserInA = crm.CreateOrganizationService(CreateUser(businessUnitA, localAccountRoleId).Id);
            var ownedInA = CreateAccount(crm.CreateOrganizationService(userInA.Id), "Owned in A", null);
            var ownedInRoot = CreateAccount(admin, "Owned in the root", null);

            otherUserInA.Retrieve(Account.EntityLogicalName, ownedInA, new ColumnSet("name"));
            Assert.Throws<FaultException>(() => otherUserInA.Retrieve(Account.EntityLogicalName, ownedInRoot, new ColumnSet("name")));
        }

        [Fact]
        public void TestTeamRoleReachesTheTeamsBusinessUnit()
        {
            Start(staysSettings);
            var user = CreateUser(crm.RootBusinessUnit);
            var team = crm.CreateTeam(admin, businessUnitA, localAccountRoleId);
            crm.AddUsersToTeam(team.ToEntityReference(), user.ToEntityReference());
            var member = crm.CreateOrganizationService(user.Id);
            var inA = CreateAccount(admin, "In A", businessUnitA);
            var inB = CreateAccount(admin, "In B", businessUnitB);

            member.Retrieve(Account.EntityLogicalName, inA, new ColumnSet("name"));
            Assert.Throws<FaultException>(() => member.Retrieve(Account.EntityLogicalName, inB, new ColumnSet("name")));

            // The member sits in the root business unit: a new record lands there unless a business unit is named.
            var created = CreateAccount(member, "Created into A", businessUnitA);
            Assert.Equal(businessUnitA.Id, BusinessUnitOf(created));
            Assert.Throws<FaultException>(() => CreateAccount(member, "Created without a business unit", null));
        }

        [Fact]
        public void TestCreateIntoNamedBusinessUnitNeedsARoleThatReachesIt()
        {
            Start(staysSettings);
            var userInA = crm.CreateOrganizationService(CreateUser(businessUnitA, localAccountRoleId).Id);

            var ex = Assert.Throws<FaultException>(() => CreateAccount(userInA, "Into B", businessUnitB));

            Assert.Contains("does not have Create access", ex.Message);
            Assert.Empty(admin.RetrieveMultiple(new QueryExpression(Account.EntityLogicalName)).Entities);
        }

        [Fact]
        public void TestUnknownNamedBusinessUnitIsRefused()
        {
            Start(staysSettings);

            Assert.ThrowsAny<Exception>(() =>
                CreateAccount(admin, "Nowhere", new EntityReference(BusinessUnit.EntityLogicalName, Guid.NewGuid())));
        }
    }
}
