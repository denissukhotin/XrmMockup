using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>A query returns of a linked entity only the columns its link asks for.</summary>
    public class TestLinkedColumns : UnitTestBase
    {
        private readonly Guid employee;

        public TestLinkedColumns(XrmMockupFixture fixture) : base(fixture)
        {
            var manager = orgAdminService.Create(new Contact { FirstName = "Mary", LastName = "Manager" });
            var account = orgAdminService.Create(new Account
            {
                Name = "Contoso",
                AccountNumber = "4711",
                PrimaryContactId = new EntityReference(Contact.EntityLogicalName, manager)
            });
            employee = orgAdminService.Create(new Contact { FirstName = "John", ParentCustomerId = new EntityReference(Account.EntityLogicalName, account) });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TestLinksReturnTheColumnsTheyAskFor(bool allColumnsOfTheContact)
        {
            var query = QueryWithNestedLink(new ColumnSet("name"), new ColumnSet("lastname"));
            query.ColumnSet = allColumnsOfTheContact ? new ColumnSet(true) : new ColumnSet("firstname");

            var contact = Assert.Single(orgAdminService.RetrieveMultiple(query).Entities);

            Assert.Equal(new[] { "account.name", "manager.lastname" }, LinkedColumnsOf(contact));
            Assert.Equal("Contoso", contact.GetAttributeValue<AliasedValue>("account.name").Value);
            Assert.Equal("Manager", contact.GetAttributeValue<AliasedValue>("manager.lastname").Value);
        }

        [Fact]
        public void TestLinkThatAsksForNoColumnsReturnsNone()
        {
            var contact = Assert.Single(orgAdminService.RetrieveMultiple(QueryWithNestedLink(new ColumnSet(), new ColumnSet("lastname"))).Entities);

            Assert.Equal(new[] { "manager.lastname" }, LinkedColumnsOf(contact));
        }

        [Fact]
        public void TestLinkThatAsksForAllColumnsReturnsThem()
        {
            var contact = Assert.Single(orgAdminService.RetrieveMultiple(QueryWithNestedLink(new ColumnSet(true), new ColumnSet("lastname"))).Entities);

            var linked = LinkedColumnsOf(contact);
            Assert.Contains("account.name", linked);
            Assert.Contains("account.accountnumber", linked);
            Assert.Equal(new[] { "manager.lastname" }, linked.Where(column => column.StartsWith("manager.")));
        }

        [Fact]
        public void TestLinksOfFetchXmlReturnTheColumnsTheyAskFor()
        {
            var contact = Assert.Single(orgAdminService.RetrieveMultiple(new FetchExpression($@"
                <fetch><entity name='contact'><attribute name='firstname'/>
                    <filter><condition attribute='contactid' operator='eq' value='{employee}'/></filter>
                    <link-entity name='account' from='accountid' to='parentcustomerid' alias='account'><attribute name='name'/>
                        <link-entity name='contact' from='contactid' to='primarycontactid' alias='manager'><attribute name='lastname'/></link-entity>
                    </link-entity>
                </entity></fetch>")).Entities);

            Assert.Equal(new[] { "account.name", "manager.lastname" }, LinkedColumnsOf(contact));
        }

        /// <summary>The employee with the account and, linked to the account, its manager.</summary>
        private QueryExpression QueryWithNestedLink(ColumnSet ofTheAccount, ColumnSet ofTheManager)
        {
            var query = new QueryExpression(Contact.EntityLogicalName) { ColumnSet = new ColumnSet("firstname") };
            query.Criteria.AddCondition("contactid", ConditionOperator.Equal, employee);
            var account = query.AddLink(Account.EntityLogicalName, "parentcustomerid", "accountid");
            account.EntityAlias = "account";
            account.Columns = ofTheAccount;
            // The condition is on a column nobody asks for.
            account.LinkCriteria.AddCondition("accountnumber", ConditionOperator.Equal, "4711");
            var manager = account.AddLink(Contact.EntityLogicalName, "primarycontactid", "contactid");
            manager.EntityAlias = "manager";
            manager.Columns = ofTheManager;
            return query;
        }

        private static string[] LinkedColumnsOf(Entity record) =>
            record.Attributes.Keys.Where(column => column.Contains('.')).OrderBy(column => column, StringComparer.Ordinal).ToArray();
    }
}
