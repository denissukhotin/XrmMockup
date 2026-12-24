using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using System.Linq;
using System.ServiceModel;
using Xunit;
using Task = DG.XrmFramework.BusinessDomain.ServiceContext.Task;

namespace DG.XrmMockupTest
{
    /// <summary>The delete of a record that others point to through a relationship with the delete behavior Restrict.</summary>
    public class TestDeleteRestricted : RequestHandlerTestBase
    {
        public TestDeleteRestricted(XrmMockupFixture fixture) : base(fixture) { }

        private bool Exists(EntityReference record) => All(record.LogicalName).Entities.Any(e => e.Id == record.Id);

        [Fact]
        public void TestDeleteOfARecordInUseIsRefusedUntilItIsNoLongerUsed()
        {
            var currency = new EntityReference("transactioncurrency", orgAdminService.Create(new TransactionCurrency { ExchangeRate = 0.5m, CurrencyPrecision = 2 }));
            var parent = orgAdminService.Create(new ctx_parent { ctx_Name = "In use", TransactionCurrencyId = currency });

            var refusal = Assert.Throws<FaultException>(() => orgAdminService.Delete(currency.LogicalName, currency.Id));

            Assert.Contains("associated with another object", refusal.Message);
            Assert.True(Exists(currency));

            orgAdminService.Delete("ctx_parent", parent);
            orgAdminService.Delete(currency.LogicalName, currency.Id);
            Assert.False(Exists(currency));
        }

        [Fact]
        public void TestRefusalComesBeforeAnyChangeToOtherRelatedRecords()
        {
            var contactMetadata = CloneMetadata(metadata.EntityMetadata["contact"]);
            var restricting = contactMetadata.OneToManyRelationships.Single(r => r.SchemaName == "ctx_contact_ctx_parent");
            restricting.CascadeConfiguration.Delete = CascadeType.Restrict;
            // Last, so that the cascade to tasks and the links of accounts come first in the metadata.
            Set(contactMetadata, "OneToManyRelationships",
                contactMetadata.OneToManyRelationships.Where(r => r != restricting).Concat(new[] { restricting }).ToArray());
            metadata.EntityMetadata["contact"] = contactMetadata;

            var contact = new EntityReference("contact", orgAdminService.Create(new Contact { FirstName = "Kept" }));
            var task = new EntityReference("task", orgAdminService.Create(new Task { Subject = "Would be deleted", RegardingObjectId = contact }));
            var account = orgAdminService.Create(new Account { Name = "Would lose its link", PrimaryContactId = contact });
            orgAdminService.Create(new ctx_parent { ctx_Name = "Restricts", ctx_ContactId = contact });

            Assert.Throws<FaultException>(() => orgAdminService.Delete(contact.LogicalName, contact.Id));

            Assert.True(Exists(contact));
            Assert.True(Exists(task));
            Assert.Equal(contact.Id, Read("account", account).GetAttributeValue<EntityReference>("primarycontactid").Id);
        }
    }
}
