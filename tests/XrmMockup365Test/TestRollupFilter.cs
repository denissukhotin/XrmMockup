using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>A rollup column that counts only the related records its filter lets through.</summary>
    public class TestRollupFilter : RequestHandlerTestBase
    {
        public TestRollupFilter(XrmMockupFixture fixture) : base(fixture) { }

        [Theory]
        [InlineData("Equal", 1)]
        [InlineData("Contains", 1)]
        [InlineData("NotEqual", 2)]
        [InlineData("DoesNotContain", 2)]
        [InlineData("Null", 1)]
        [InlineData("NotNull", 2)]
        public void TestEmptyColumnSatisfiesOnlyNegatedConditionsAndIsEmpty(string conditionOperator, int expected)
        {
            Assert.Equal(expected, Count(Condition("ctx_name", conditionOperator, "Counted", result: "Filter_1"),
                new ctx_child { ctx_Name = "Counted" }, new ctx_child { ctx_Name = "Other" }, new ctx_child()));
        }

        [Theory]
        [InlineData("And", 0)]
        [InlineData("Or", 1)]
        public void TestEmptyColumnNextToAConditionThatHolds(string logicalOperator, int expected)
        {
            Assert.Equal(expected, Count(
                Condition("ctx_name", "Equal", "Counted", result: "Filter_2") +
                Condition("ctx_allowance", "NotNull", null, result: "Filter_3") +
                Activity("EvaluateLogicalCondition",
                    $@"<InArgument x:TypeArguments=""mxsq:LogicalOperator"" x:Key=""LogicalOperator"">{logicalOperator}</InArgument>
                    <InArgument x:TypeArguments=""x:Boolean"" x:Key=""LeftOperand"">[Filter_2]</InArgument>
                    <InArgument x:TypeArguments=""x:Boolean"" x:Key=""RightOperand"">[Filter_3]</InArgument>
                    <OutArgument x:TypeArguments=""x:Boolean"" x:Key=""Result"">[Filter_1]</OutArgument>"),
                new ctx_child { ctx_Allowance = 100m }));
        }

        /// <summary>How many of these children the filter lets through; its result is in Filter_1.</summary>
        private int? Count(string filter, params ctx_child[] children)
        {
            // The rule of the existing Sum over the allowance of the children, with Count over their ids and the filter where
            // Dataverse writes it: its variables before the relationship, its conditions after it.
            var table = CloneMetadata(metadata.EntityMetadata["ctx_parent"]);
            var sum = (MoneyAttributeMetadata)table.Attributes.Single(a => a.LogicalName == "ctx_totalallowance");
            var definition = sum.FormulaDefinition
                .Replace("\"ExpressionOperator\">Sum<", "\"ExpressionOperator\">Count<")
                .Replace("Attribute=\"ctx_allowance\"", "Attribute=\"ctx_childid\"")
                .Replace(" xmlns:mxswa=", " xmlns:mxsq=\"clr-namespace:Microsoft.Xrm.Sdk.Query;assembly=Microsoft.Xrm.Sdk, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" xmlns:mxswa=")
                .Replace("<Sequence DisplayName=\"Target\">", "<Sequence DisplayName=\"Target\"><Sequence.Variables>" +
                    "<Variable x:TypeArguments=\"x:Boolean\" Default=\"False\" Name=\"Filter_1\" /></Sequence.Variables>")
                .Replace("</Sequence><Sequence DisplayName=\"Aggregate\">", filter + "</Sequence><Sequence DisplayName=\"Aggregate\">");
            Assert.Contains(filter, definition);
            var count = new IntegerAttributeMetadata("ctx_ChildCount") { LogicalName = "ctx_childcount", SourceType = sum.SourceType, FormulaDefinition = definition };
            Set(count, "IsValidForRead", true);
            Set(table, "Attributes", table.Attributes.Concat(new[] { count }).ToArray());
            metadata.EntityMetadata["ctx_parent"] = table;

            var parent = new EntityReference("ctx_parent", orgAdminService.Create(new ctx_parent { ctx_Name = "Parent" }));
            foreach (var child in children)
            {
                child.ctx_ParentId = parent;
                orgAdminService.Create(child);
            }
            orgAdminService.Execute(new CalculateRollupFieldRequest { Target = parent, FieldName = "ctx_childcount" });
            return Read(parent.LogicalName, parent.Id).GetAttributeValue<int?>("ctx_childcount");
        }

        /// <summary>A condition on a column of the child; "is empty" and "is not empty" are written without a value.</summary>
        private static string Condition(string column, string conditionOperator, string text, string result)
        {
            var withValue = conditionOperator != "Null" && conditionOperator != "NotNull";
            return $@"<mxswa:GetEntityProperty Attribute=""{column}"" Entity=""[InputEntities(&quot;primaryEntity&quot;)]"" EntityName=""ctx_child"" Value=""[{result}_operand]"">
                <mxswa:GetEntityProperty.TargetType><InArgument x:TypeArguments=""s:Type""><mxswa:ReferenceLiteral x:TypeArguments=""s:Type""><x:Null /></mxswa:ReferenceLiteral></InArgument></mxswa:GetEntityProperty.TargetType>
                </mxswa:GetEntityProperty>" +
                (withValue ? Activity("EvaluateExpression",
                    $@"<InArgument x:TypeArguments=""x:String"" x:Key=""ExpressionOperator"">CreateCrmType</InArgument>
                    <InArgument x:TypeArguments=""s:Object[]"" x:Key=""Parameters"">[New Object() {{ Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.String, ""{text}"", ""Text"" }}]</InArgument>
                    <InArgument x:TypeArguments=""s:Type"" x:Key=""TargetType""><mxswa:ReferenceLiteral x:TypeArguments=""s:Type"" Value=""x:String"" /></InArgument>
                    <OutArgument x:TypeArguments=""x:Object"" x:Key=""Result"">[{result}_value]</OutArgument>") : "") +
                Activity("EvaluateCondition",
                    $@"<InArgument x:TypeArguments=""mxsq:ConditionOperator"" x:Key=""ConditionOperator"">{conditionOperator}</InArgument>" +
                    (withValue ? $@"<InArgument x:TypeArguments=""s:Object[]"" x:Key=""Parameters"">[New Object() {{ {result}_value }}]</InArgument>" : "") +
                    $@"<InArgument x:TypeArguments=""x:Object"" x:Key=""Operand"">[{result}_operand]</InArgument>
                    <OutArgument x:TypeArguments=""x:Boolean"" x:Key=""Result"">[{result}]</OutArgument>");
        }

        private static string Activity(string name, string arguments) =>
            $@"<mxswa:ActivityReference AssemblyQualifiedName=""Microsoft.Crm.Workflow.Activities.{name}, Microsoft.Crm.Workflow, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"" DisplayName=""{name}"">
            <mxswa:ActivityReference.Arguments>{arguments}</mxswa:ActivityReference.Arguments></mxswa:ActivityReference>";
    }
}
