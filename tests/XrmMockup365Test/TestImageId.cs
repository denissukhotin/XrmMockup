using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>The id column Dataverse keeps next to an image column.</summary>
    public class TestImageId : UnitTestBase
    {
        private static readonly byte[] image = { 1, 2, 3 };

        public TestImageId(XrmMockupFixture fixture) : base(fixture) { }

        private Guid? ImageId(Guid account) =>
            orgAdminService.Retrieve("account", account, new ColumnSet("entityimageid")).GetAttributeValue<Guid?>("entityimageid");

        [Fact]
        public void TestRecordWithAnImageReturnsItsId()
        {
            var account = orgAdminService.Create(new Account { Name = "With image", ["entityimage"] = image });

            var id = ImageId(account);
            Assert.NotNull(id);
            Assert.NotEqual(Guid.Empty, id);

            var query = new QueryExpression("account") { ColumnSet = new ColumnSet("entityimageid") };
            query.Criteria.AddCondition("entityimageid", ConditionOperator.NotNull);
            Assert.Equal(id, Assert.Single(orgAdminService.RetrieveMultiple(query).Entities).GetAttributeValue<Guid?>("entityimageid"));
        }

        [Fact]
        public void TestRecordWithoutAnImageHasNoId()
        {
            Assert.Null(ImageId(orgAdminService.Create(new Account { Name = "Without image" })));
        }

        [Fact]
        public void TestIdFollowsTheImage()
        {
            var account = orgAdminService.Create(new Account { Name = "Without image" });

            orgAdminService.Update(new Account(account) { ["entityimage"] = image });
            var id = ImageId(account);
            Assert.NotNull(id);

            // Another image and a change of another column keep the id.
            orgAdminService.Update(new Account(account) { ["entityimage"] = new byte[] { 4, 5, 6 } });
            orgAdminService.Update(new Account(account) { Name = "Renamed" });
            Assert.Equal(id, ImageId(account));

            orgAdminService.Update(new Account(account) { ["entityimage"] = null });
            Assert.Null(ImageId(account));
        }
    }
}
