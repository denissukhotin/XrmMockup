using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.ServiceModel;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// A query is refused when the user holds no Read privilege on one of its tables, and names the missing one.
    /// </summary>
    public class TestQueryWithoutReadPrivilege : RequestHandlerTestBase
    {
        public TestQueryWithoutReadPrivilege(XrmMockupFixture fixture) : base(fixture) { }

        private IOrganizationService UserWith(string role) =>
            crm.CreateOrganizationService(crm.CreateUser(orgAdminService, crm.RootBusinessUnit, crm.GetSecurityRole(role).RoleId).Id);

        public static IEnumerable<object[]> QueriesThatReadContacts()
        {
            object[] Query(string name, QueryBase query) => new object[] { name, query };

            var byAttribute = new QueryByAttribute("contact") { ColumnSet = new ColumnSet("lastname") };
            byAttribute.AddAttributeValue("lastname", "Any");
            var nested = new QueryExpression("account");
            nested.AddLink("businessunit", "owningbusinessunit", "businessunitid")
                .AddLink("contact", "businessunitid", "owningbusinessunit", JoinOperator.LeftOuter);

            yield return Query("QueryExpression", new QueryExpression("contact"));
            yield return Query("QueryByAttribute", byAttribute);
            yield return Query("FetchXML", new FetchExpression("<fetch><entity name='contact'><attribute name='lastname'/></entity></fetch>"));
            yield return Query("aggregate", new FetchExpression(
                "<fetch aggregate='true'><entity name='contact'><attribute name='contactid' alias='n' aggregate='count'/></entity></fetch>"));
            yield return Query("outer link", new FetchExpression(
                "<fetch><entity name='account'><link-entity name='contact' from='contactid' to='primarycontactid' link-type='outer'/></entity></fetch>"));
            yield return Query("nested link", nested);
        }

        [Theory]
        [MemberData(nameof(QueriesThatReadContacts))]
        public void TestQueryIsRefusedAndNamesTheMissingPrivilege(string kind, QueryBase query)
        {
            var user = UserWith("XrmMockup Test No Contact Access");

            var error = Assert.Throws<FaultException<OrganizationServiceFault>>(() => user.RetrieveMultiple(query));

            Assert.True(error.Message.Contains("prvReadContact") && error.Message.Contains("'contact'"), $"{kind}: {error.Message}");
            Assert.Equal(-2147220960, error.Detail.ErrorCode);
        }

        [Fact]
        public void TestReadAtUserLevelWithoutOwnRecordsGivesAnEmptyList()
        {
            orgAdminService.Create(new Contact { LastName = "Of the administrator" });

            Assert.Empty(UserWith("XrmMockup Test User").RetrieveMultiple(new QueryExpression("contact")).Entities);
        }

        [Fact]
        public void TestReadsOfTheSimulatorItselfNeedNoPrivilege()
        {
            // Of the roles in the metadata, only the administrator's grants Read on these two.
            AddTable("entitymap", Text("sourceentityname"), Text("targetentityname"));
            AddTable("attributemap", Lookup("entitymapid", "entitymap"), Text("sourceattributename"), Text("targetattributename"));
            var user = UserWith("XrmMockup Test Read Only");
            var account = orgAdminService.Create(new Account { Name = "Source" });

            var initialized = (InitializeFromResponse)user.Execute(new InitializeFromRequest
            {
                EntityMoniker = new EntityReference("account", account), TargetEntityName = "contact", TargetFieldType = TargetFieldType.All
            });

            Assert.Equal("contact", initialized.Entity.LogicalName);
            Assert.Throws<FaultException<OrganizationServiceFault>>(() => user.RetrieveMultiple(new QueryExpression("entitymap")));
        }

        [Fact]
        public void TestReadThroughATeamIsEnough()
        {
            var user = crm.CreateUser(orgAdminService, crm.RootBusinessUnit, crm.GetSecurityRole("XrmMockup Test No Contact Access").RoleId);
            var team = crm.CreateTeam(orgAdminService, crm.RootBusinessUnit, crm.GetSecurityRole("XrmMockup Test User").RoleId);
            crm.AddUsersToTeam(team.ToEntityReference(), user.ToEntityReference());
            var ofTheTeam = orgAdminService.Create(new Contact { LastName = "Of the team", OwnerId = team.ToEntityReference() });
            orgAdminService.Create(new Contact { LastName = "Of the administrator" });

            var found = crm.CreateOrganizationService(user.Id).RetrieveMultiple(new QueryExpression("contact")).Entities;

            Assert.Equal(ofTheTeam, Assert.Single(found).Id);
        }
    }
}
