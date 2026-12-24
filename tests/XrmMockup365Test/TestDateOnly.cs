using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>Columns with the behavior Date Only hold a date without a time zone.</summary>
    public class TestDateOnly : UnitTestBase
    {
        private static readonly DateTime date = new DateTime(2026, 11, 24);
        private static readonly DateTime utcDate = DateTime.SpecifyKind(date, DateTimeKind.Utc);

        public TestDateOnly(XrmMockupFixture fixture) : base(fixture) { }

        private void AssertIsPlainDate(object value)
        {
            Assert.Equal(date, value);
            Assert.Equal(DateTimeKind.Unspecified, ((DateTime)value).Kind);
        }

        [Fact]
        public void TestDateWrittenWithTheUtcMarkIsReadWithoutIt()
        {
            var contact = orgAdminService.Create(new Contact { FirstName = "Created", ["birthdate"] = utcDate });
            AssertIsPlainDate(orgAdminService.Retrieve("contact", contact, new ColumnSet("birthdate"))["birthdate"]);

            orgAdminService.Update(new Contact(contact) { ["birthdate"] = null, ["anniversary"] = utcDate });
            var updated = Assert.Single(orgAdminService.RetrieveMultiple(new QueryExpression("contact") { ColumnSet = new ColumnSet("anniversary") }).Entities);
            AssertIsPlainDate(updated["anniversary"]);
        }

        [Fact]
        public void TestDateWithATimeKeepsTheUtcMark()
        {
            var task = orgAdminService.Create(new Entity("task") { ["scheduledend"] = utcDate });

            var read = (DateTime)orgAdminService.Retrieve("task", task, new ColumnSet("scheduledend"))["scheduledend"];
            Assert.Equal(DateTimeKind.Utc, read.Kind);
        }

        [Theory]
        [InlineData(DateTimeKind.Utc)]
        [InlineData(DateTimeKind.Unspecified)]
        public void TestDateIsFoundWithAndWithoutTheUtcMark(DateTimeKind kind)
        {
            orgAdminService.Create(new Contact { FirstName = "Found", ["birthdate"] = utcDate });
            orgAdminService.Create(new Contact { FirstName = "Other", ["birthdate"] = utcDate.AddDays(1) });

            var query = new QueryExpression("contact") { ColumnSet = new ColumnSet("firstname") };
            query.Criteria.AddCondition("birthdate", ConditionOperator.Equal, DateTime.SpecifyKind(date, kind));

            Assert.Equal("Found", Assert.Single(orgAdminService.RetrieveMultiple(query).Entities)["firstname"]);
        }
    }
}
