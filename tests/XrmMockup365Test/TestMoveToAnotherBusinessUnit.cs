using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// With record ownership across business units, moving a record to another business unit needs the Assign right,
    /// although the owner stays the same. The users reach both business units through a team in each.
    /// </summary>
    public class TestMoveToAnotherBusinessUnit : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings settings;

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;
        private readonly Guid editRole;
        private readonly Guid editAndAssignRole;
        private readonly EntityReference businessUnitA;
        private readonly EntityReference businessUnitB;
        private readonly Guid accountInA;

        public TestMoveToAnotherBusinessUnit(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (settings == null)
                    settings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.RecordOwnershipAcrossBusinessUnits = true;
                        s.AlwaysMoveRecordToOwnerBusinessUnit = false;
                    });
            }

            crm = XrmMockup365.GetInstance(settings);
            crm.DisableRegisteredPlugins(true); // The plugins on accounts need rights of their own.
            admin = crm.GetAdminService();

            editRole = AddRole("Edit accounts", AccessRights.ReadAccess, AccessRights.WriteAccess, AccessRights.AppendAccess);
            editAndAssignRole = AddRole("Edit and assign accounts",
                AccessRights.ReadAccess, AccessRights.WriteAccess, AccessRights.AppendAccess, AccessRights.AssignAccess);

            // After the roles: a new business unit gets its own copy of every role that exists.
            businessUnitA = CreateBusinessUnit("Business Unit A");
            businessUnitB = CreateBusinessUnit("Business Unit B");
            accountInA = admin.Create(new Account { Name = "In A", ["owningbusinessunit"] = businessUnitA });
        }

        private Guid AddRole(string name, params AccessRights[] rightsOnAccounts)
        {
            Dictionary<AccessRights, DG.Tools.XrmMockup.RolePrivilege> Grant(PrivilegeDepth depth, params AccessRights[] rights) =>
                rights.ToDictionary(r => r, r => new DG.Tools.XrmMockup.RolePrivilege { AccessRight = r, PrivilegeDepth = depth });

            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = name;
            role.Privileges["account"] = Grant(PrivilegeDepth.Local, rightsOnAccounts);
            role.Privileges["businessunit"] = Grant(PrivilegeDepth.Global, AccessRights.ReadAccess); // No Append To: a move does not need it.
            crm.AddSecurityRole(role);
            return crm.GetSecurityRole(name).RoleId;
        }

        private EntityReference CreateBusinessUnit(string name) => new EntityReference(BusinessUnit.EntityLogicalName,
            admin.Create(new BusinessUnit { ParentBusinessUnitId = crm.RootBusinessUnit, Name = name }));

        private IOrganizationService MemberWith(Guid roleInA, Guid roleInB)
        {
            var user = crm.CreateUser(admin, crm.RootBusinessUnit);
            foreach (var team in new[] { crm.CreateTeam(admin, businessUnitA, roleInA), crm.CreateTeam(admin, businessUnitB, roleInB) })
                crm.AddUsersToTeam(team.ToEntityReference(), user.ToEntityReference());
            return crm.CreateOrganizationService(user.Id);
        }

        private Account Moved(EntityReference businessUnit) =>
            new Account(accountInA) { Name = "Edited", ["owningbusinessunit"] = businessUnit };

        private void AssertAccount(string name, EntityReference businessUnit)
        {
            var account = admin.Retrieve(Account.EntityLogicalName, accountInA, new ColumnSet("name", "owningbusinessunit"));
            Assert.Equal(name, account.GetAttributeValue<string>("name"));
            Assert.Equal(businessUnit.Id, account.GetAttributeValue<EntityReference>("owningbusinessunit").Id);
        }

        public static IEnumerable<object[]> Updates()
        {
            object[] Update(string name, Func<Entity, OrganizationRequest> request) => new object[] { name, request };

            yield return Update("Update", target => new UpdateRequest { Target = target });
            yield return Update("Upsert", target => new UpsertRequest { Target = target });
            yield return Update("UpdateMultiple", target => new UpdateMultipleRequest
            {
                Targets = new EntityCollection(new[] { target }) { EntityName = target.LogicalName }
            });
        }

        [Theory]
        [MemberData(nameof(Updates))]
        public void TestMoveWithoutAssignIsRefused(string kind, Func<Entity, OrganizationRequest> request)
        {
            var member = MemberWith(editRole, editRole);

            var error = Assert.Throws<FaultException<OrganizationServiceFault>>(() => member.Execute(request(Moved(businessUnitB))));

            Assert.True(error.Message.Contains("prvAssignAccount"), $"{kind}: {error.Message}");
            Assert.Equal(-2147220960, error.Detail.ErrorCode);
            AssertAccount("In A", businessUnitA);
        }

        [Fact]
        public void TestMoveWithAssignWorks()
        {
            MemberWith(editAndAssignRole, editAndAssignRole).Update(Moved(businessUnitB));

            AssertAccount("Edited", businessUnitB);
        }

        [Fact]
        public void TestAssignMustReachTheRecord()
        {
            var member = MemberWith(editRole, editAndAssignRole);

            var error = Assert.ThrowsAny<FaultException>(() => member.Update(Moved(businessUnitB)));

            Assert.Contains("does not have assign access", error.Message);
            AssertAccount("In A", businessUnitA);
        }

        [Fact]
        public void TestNamingTheSameBusinessUnitNeedsNoAssign()
        {
            MemberWith(editRole, editRole).Update(Moved(businessUnitA));

            AssertAccount("Edited", businessUnitA);
        }
    }
}
