using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>A decimal column stores the other number types as a decimal.</summary>
    public class TestDecimalColumn : UnitTestBase
    {
        public TestDecimalColumn(XrmMockupFixture fixture) : base(fixture) { }

        private object ExchangeRateOf(System.Guid currency) =>
            orgAdminService.Retrieve(TransactionCurrency.EntityLogicalName, currency, new ColumnSet("exchangerate"))["exchangerate"];

        [Fact]
        public void TestDoubleAndWholeNumberAreStoredAsDecimal()
        {
            var currency = orgAdminService.Create(new TransactionCurrency { ["exchangerate"] = 37.5d });
            Assert.Equal(37.5m, ExchangeRateOf(currency));

            orgAdminService.Update(new TransactionCurrency(currency) { ["exchangerate"] = 100 });
            Assert.Equal(100m, ExchangeRateOf(currency));
        }
    }
}
