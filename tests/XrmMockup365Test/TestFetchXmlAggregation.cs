using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>FetchXML with aggregate='true': totals, grouping, and grouping by parts of a date.</summary>
    public class TestFetchXmlAggregation : UnitTestBase
    {
        public TestFetchXmlAggregation(XrmMockupFixture fixture) : base(fixture)
        {
            CreateAccount("A", 10, 100);
            CreateAccount("A", 20, 50);
            CreateAccount("B", null, 7);
            CreateAccount(null, 5, null);

            foreach (var birthDate in new[] { new DateTime(2025, 11, 24), new DateTime(2026, 11, 24), new DateTime(2026, 11, 25) })
                orgAdminService.Create(new Contact { LastName = "Aggregate", BirthDate = birthDate });
        }

        private Guid CreateAccount(string city, int? employees, decimal? revenue) =>
            orgAdminService.Create(new Account
            {
                Name = "Aggregate",
                Address1_City = city,
                NumberOfEmployees = employees,
                Revenue = revenue
            });

        private List<Entity> Fetch(string columns, string fetchAttributes = "", string table = "account") =>
            orgAdminService.RetrieveMultiple(new FetchExpression(
                $"<fetch aggregate='true' {fetchAttributes}><entity name='{table}'>{columns}</entity></fetch>")).Entities.ToList();

        private static object Value(Entity row, string alias) => row.GetAttributeValue<AliasedValue>(alias)?.Value;

        [Fact]
        public void TotalsOfAllRowsComeBackUnderTheirAliases()
        {
            var row = Assert.Single(Fetch(@"
                <attribute name='accountid' alias='rows' aggregate='count' />
                <attribute name='numberofemployees' alias='filled' aggregate='countcolumn' />
                <attribute name='numberofemployees' alias='sum' aggregate='sum' />
                <attribute name='numberofemployees' alias='avg' aggregate='avg' />
                <attribute name='numberofemployees' alias='min' aggregate='min' />
                <attribute name='numberofemployees' alias='max' aggregate='max' />
                <attribute name='revenue' alias='revenue' aggregate='sum' />"));

            Assert.Equal(4, Value(row, "rows"));
            Assert.Equal(3, Value(row, "filled"));
            Assert.Equal(35, Value(row, "sum"));
            Assert.Equal(11.67m, Math.Round(Convert.ToDecimal(Value(row, "avg")), 2));
            Assert.Equal(5, Value(row, "min"));
            Assert.Equal(20, Value(row, "max"));
            Assert.Equal(157m, ((Money)Value(row, "revenue")).Value);
        }

        [Fact]
        public void RowsAreGroupedFilteredAndOrderedByAlias()
        {
            var rows = Fetch(@"
                <attribute name='address1_city' alias='city' groupby='true' />
                <attribute name='accountid' alias='rows' aggregate='count' />
                <filter><condition attribute='address1_city' operator='not-null' /></filter>
                <order alias='rows' descending='true' />");

            Assert.Equal(new object[] { "A", "B" }, rows.Select(r => Value(r, "city")));
            Assert.Equal(new object[] { 2, 1 }, rows.Select(r => Value(r, "rows")));
        }

        [Fact]
        public void AnEmptyGroupValueIsLeftOut()
        {
            var row = Assert.Single(Fetch(@"
                <attribute name='address1_city' alias='city' groupby='true' />
                <attribute name='accountid' alias='rows' aggregate='count' />
                <filter><condition attribute='address1_city' operator='null' /></filter>"));

            Assert.False(row.Contains("city"));
            Assert.Equal(1, Value(row, "rows"));
        }

        [Fact]
        public void DatesAreGroupedByYearMonthAndDay()
        {
            var rows = Fetch(@"
                <attribute name='birthdate' alias='year' groupby='true' dategrouping='year' />
                <attribute name='birthdate' alias='month' groupby='true' dategrouping='month' />
                <attribute name='birthdate' alias='day' groupby='true' dategrouping='day' />
                <attribute name='contactid' alias='rows' aggregate='count' />
                <filter><condition attribute='birthdate' operator='not-null' /></filter>
                <order alias='year' /><order alias='month' /><order alias='day' />", table: "contact");

            Assert.Equal(new[] { "2025-11-24", "2026-11-24", "2026-11-25" }, rows.Select(r => $"{Value(r, "year")}-{Value(r, "month")}-{Value(r, "day")}"));
        }

        [Fact]
        public void RowsOfOneMonthMakeOneGroup()
        {
            var rows = Fetch(@"
                <attribute name='birthdate' alias='month' groupby='true' dategrouping='month' />
                <attribute name='contactid' alias='rows' aggregate='count' />
                <filter><condition attribute='birthdate' operator='not-null' /></filter>", table: "contact");

            var row = Assert.Single(rows);
            Assert.Equal(11, Value(row, "month"));
            Assert.Equal(3, Value(row, "rows"));
        }

        [Fact]
        public void GroupingByADateWithoutDateGroupingIsRefused()
        {
            var error = Assert.Throws<FaultException>(() => Fetch(@"
                <attribute name='birthdate' alias='date' groupby='true' />
                <attribute name='contactid' alias='rows' aggregate='count' />", table: "contact"));

            Assert.Contains("dategrouping", error.Message);
        }

        [Fact]
        public void QueryExpressionGroupingByADateFollowsTheSameRules()
        {
            QueryExpression Query(XrmDateTimeGrouping grouping)
            {
                var query = new QueryExpression(Contact.EntityLogicalName) { ColumnSet = new ColumnSet(false) };
                query.ColumnSet.AttributeExpressions.Add(new XrmAttributeExpression { AttributeName = "birthdate", Alias = "date", HasGroupBy = true, DateTimeGrouping = grouping });
                query.Criteria.AddCondition("birthdate", ConditionOperator.NotNull);
                query.Orders.Add(new OrderExpression { Alias = "date", OrderType = OrderType.Ascending });
                return query;
            }

            Assert.Equal(new object[] { 24, 25 }, orgAdminService.RetrieveMultiple(Query(XrmDateTimeGrouping.Day)).Entities.Select(r => Value(r, "date")));
            Assert.Throws<FaultException>(() => orgAdminService.RetrieveMultiple(Query(XrmDateTimeGrouping.None)));
        }

        [Fact]
        public void ColumnsOfALinkedTableCanBeGroupedBy()
        {
            var account = CreateAccount("C", 1, 1);
            orgAdminService.Create(new Contact { LastName = "One", ParentCustomerId = new EntityReference(Account.EntityLogicalName, account) });
            orgAdminService.Create(new Contact { LastName = "Two", ParentCustomerId = new EntityReference(Account.EntityLogicalName, account) });

            var row = Assert.Single(orgAdminService.RetrieveMultiple(new FetchExpression(@"
                <fetch aggregate='true'><entity name='contact'>
                  <attribute name='contactid' alias='contacts' aggregate='count' />
                  <link-entity name='account' from='accountid' to='parentcustomerid' alias='a'>
                    <attribute name='address1_city' alias='city' groupby='true' />
                  </link-entity>
                </entity></fetch>")).Entities);

            Assert.Equal("C", Value(row, "city"));
            Assert.Equal(2, Value(row, "contacts"));
        }

        [Fact]
        public void GroupsComeInPages()
        {
            const string columns = @"
                <attribute name='name' alias='name' groupby='true' />
                <attribute name='address1_city' alias='city' groupby='true' />
                <attribute name='accountid' alias='rows' aggregate='count' />
                <filter><condition attribute='address1_city' operator='not-null' /></filter>
                <order alias='city' />";

            Assert.Equal("A", Value(Assert.Single(Fetch(columns, "count='1' page='1'")), "city"));
            Assert.Equal("B", Value(Assert.Single(Fetch(columns, "count='1' page='2'")), "city"));
        }

        [Theory]
        [InlineData("<attribute name='numberofemployees' alias='x' aggregate='countcolumn' distinct='true' />")]
        [InlineData("<attribute name='parentaccountid' alias='x' rowaggregate='CountChildren' />")]
        [InlineData("<attribute name='createdon' alias='x' groupby='true' dategrouping='fiscal-year' />")]
        public void WhatIsNotSimulatedSaysSo(string column)
        {
            Assert.Throws<NotImplementedException>(() => Fetch(column));
        }
    }
}
