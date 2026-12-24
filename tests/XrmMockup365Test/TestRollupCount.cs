using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using System;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>A rollup column with the aggregate function Count.</summary>
    public class TestRollupCount : RequestHandlerTestBase
    {
        public TestRollupCount(XrmMockupFixture fixture) : base(fixture)
        {
            // The rule of the existing Sum over the allowance of the children, with Count over their ids: that is
            // how Dataverse writes a rollup column that counts.
            var parent = CloneMetadata(metadata.EntityMetadata["ctx_parent"]);
            var sum = (MoneyAttributeMetadata)parent.Attributes.Single(a => a.LogicalName == "ctx_totalallowance");
            var count = new IntegerAttributeMetadata("ctx_ChildCount")
            {
                LogicalName = "ctx_childcount",
                SourceType = sum.SourceType,
                FormulaDefinition = sum.FormulaDefinition
                    .Replace("\"ExpressionOperator\">Sum<", "\"ExpressionOperator\">Count<")
                    .Replace("Attribute=\"ctx_allowance\"", "Attribute=\"ctx_childid\"")
            };
            Set(count, "IsValidForRead", true);
            Set(parent, "Attributes", parent.Attributes.Concat(new[] { count }).ToArray());
            metadata.EntityMetadata["ctx_parent"] = parent;
        }

        private int? CountChildren(EntityReference parent)
        {
            orgAdminService.Execute(new CalculateRollupFieldRequest { Target = parent, FieldName = "ctx_childcount" });
            return Read(parent.LogicalName, parent.Id).GetAttributeValue<int?>("ctx_childcount");
        }

        private Guid CreateChild(EntityReference parent) =>
            orgAdminService.Create(new ctx_child { ctx_Name = "Child", ctx_ParentId = parent });

        [Fact]
        public void TestCountIsTheNumberOfRelatedRecords()
        {
            var parent = new EntityReference("ctx_parent", orgAdminService.Create(new ctx_parent { ctx_Name = "Parent" }));
            var other = new EntityReference("ctx_parent", orgAdminService.Create(new ctx_parent { ctx_Name = "Other" }));
            CreateChild(parent);
            CreateChild(parent);
            CreateChild(other);

            Assert.Equal(2, CountChildren(parent));
        }

        [Fact]
        public void TestCountGoesBackToZero()
        {
            var parent = new EntityReference("ctx_parent", orgAdminService.Create(new ctx_parent { ctx_Name = "Parent" }));
            Assert.Equal(0, CountChildren(parent));

            var child = CreateChild(parent);
            Assert.Equal(1, CountChildren(parent));

            orgAdminService.Delete("ctx_child", child);
            Assert.Equal(0, CountChildren(parent));
        }

        [Theory]
        [InlineData(AccessRights.ReadAccess, false)]
        [InlineData(AccessRights.ReadAccess | AccessRights.WriteAccess, true)]
        public void TestRecalculationNeedsWriteOnTheRecord(AccessRights rightsOnParents, bool allowed)
        {
            var parent = new EntityReference("ctx_parent", orgAdminService.Create(new ctx_parent { ctx_Name = "Parent" }));
            CreateChild(parent);
            var role = crm.CloneSecurityRole("XrmMockup Test Access Team");
            role.Name = "Parents " + rightsOnParents;
            role.Privileges["ctx_parent"] = new[] { AccessRights.ReadAccess, AccessRights.WriteAccess }
                .Where(right => rightsOnParents.HasFlag(right))
                .ToDictionary(right => right, right => new DG.Tools.XrmMockup.RolePrivilege { AccessRight = right, PrivilegeDepth = PrivilegeDepth.Global });
            crm.AddSecurityRole(role);
            var user = crm.CreateOrganizationService(crm.CreateUser(orgAdminService, crm.RootBusinessUnit, crm.GetSecurityRole(role.Name).RoleId).Id);

            var refusal = Record.Exception(() => user.Execute(new CalculateRollupFieldRequest { Target = parent, FieldName = "ctx_childcount" }));

            Assert.Equal(allowed, refusal == null);
            if (!allowed) Assert.Contains("does not have write access", refusal.Message);
            Assert.Equal(allowed ? 1 : (int?)null, Read(parent.LogicalName, parent.Id).GetAttributeValue<int?>("ctx_childcount"));
        }
    }
}
