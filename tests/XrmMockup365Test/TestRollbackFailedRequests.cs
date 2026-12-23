using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using System.Text;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.RollbackFailedRequests: a request that fails leaves nothing behind, as the Dataverse transaction.
    /// </summary>
    public class TestRollbackFailedRequests : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings rollbackSettings;
        private static XrmMockupSettings noRollbackSettings;

        // Refuses a contact named "RefuseMePostOp" after the main operation, on Create and on Update.
        private static readonly MetaPlugin[] refusingSteps = new[] { "Create", "Update" }.Select(message => new MetaPlugin
        {
            PluginTypeAssemblyName = "TestPluginAssembly365",
            AssemblyName = "DG.Some.Namespace.ContactRefuseInPostOp",
            MessageName = message,
            PrimaryEntity = "contact",
            Rank = 100,
            Stage = 40,
        }).ToArray();

        // Deletes the file of an email whose subject becomes "DeleteFileThenRefuse", then refuses the update.
        private static readonly MetaPlugin deletingFileStep = new MetaPlugin
        {
            PluginTypeAssemblyName = "TestPluginAssembly365",
            AssemblyName = "DG.Some.Namespace.EmailDeleteFileThenRefuse",
            MessageName = "Update",
            PrimaryEntity = "email",
            Rank = 100,
            Stage = 40,
        };

        public TestRollbackFailedRequests(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (rollbackSettings == null)
                {
                    noRollbackSettings = SettingsVariant.Of(fixture.Settings, s =>
                        s.IPluginMetadata = s.IPluginMetadata.Concat(refusingSteps).ToArray());
                    rollbackSettings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.IPluginMetadata = s.IPluginMetadata.Concat(refusingSteps).Concat(new[] { deletingFileStep }).ToArray();
                        s.RollbackFailedRequests = true;
                    });
                }
            }
        }

        private static int ContactCount(IOrganizationService service) =>
            service.RetrieveMultiple(new QueryExpression(Contact.EntityLogicalName)).Entities.Count;

        [Fact]
        public void TestCreateRefusedAfterTheWriteLeavesNoRecord()
        {
            var crm = XrmMockup365.GetInstance(rollbackSettings);
            var admin = crm.GetAdminService();

            Assert.Throws<InvalidPluginExecutionException>(() => admin.Create(new Contact { FirstName = "RefuseMePostOp" }));

            Assert.Equal(0, ContactCount(admin));
        }

        [Fact]
        public void TestUpdateRefusedAfterTheWriteLeavesTheRecordUnchanged()
        {
            var crm = XrmMockup365.GetInstance(rollbackSettings);
            var admin = crm.GetAdminService();
            var id = admin.Create(new Contact { FirstName = "Kept" });

            Assert.Throws<InvalidPluginExecutionException>(() => admin.Update(new Contact(id) { FirstName = "RefuseMePostOp" }));

            Assert.Equal("Kept", admin.Retrieve(Contact.EntityLogicalName, id, new ColumnSet("firstname")).GetAttributeValue<string>("firstname"));
        }

        [Fact]
        public void TestSuccessfulRequestsAreKept()
        {
            var crm = XrmMockup365.GetInstance(rollbackSettings);
            var admin = crm.GetAdminService();

            var id = admin.Create(new Contact { FirstName = "Kept" });
            admin.Update(new Contact(id) { LastName = "Too" });

            var contact = admin.Retrieve(Contact.EntityLogicalName, id, new ColumnSet("firstname", "lastname"));
            Assert.Equal("Kept", contact.GetAttributeValue<string>("firstname"));
            Assert.Equal("Too", contact.GetAttributeValue<string>("lastname"));
        }

        private static Guid UploadFile(IOrganizationService service, EntityReference email, byte[] data)
        {
            var init = (InitializeFileBlocksUploadResponse)service.Execute(new InitializeFileBlocksUploadRequest
            {
                Target = email,
                FileName = "test.txt",
                FileAttributeName = "descriptionblobid"
            });
            var blockId = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
            service.Execute(new UploadBlockRequest { FileContinuationToken = init.FileContinuationToken, BlockId = blockId, BlockData = data });
            var commit = (CommitFileBlocksUploadResponse)service.Execute(new CommitFileBlocksUploadRequest
            {
                FileContinuationToken = init.FileContinuationToken,
                BlockList = new[] { blockId },
                MimeType = "text/plain"
            });
            return commit.FileId;
        }

        private static byte[] DownloadFile(IOrganizationService service, EntityReference email)
        {
            var init = (InitializeFileBlocksDownloadResponse)service.Execute(new InitializeFileBlocksDownloadRequest
            {
                Target = email,
                FileAttributeName = "descriptionblobid"
            });
            var block = (DownloadBlockResponse)service.Execute(new DownloadBlockRequest
            {
                FileContinuationToken = init.FileContinuationToken,
                Offset = 0,
                BlockLength = init.FileSizeInBytes
            });
            return block.Data;
        }

        [Fact]
        public void TestFileDeletedByARefusedRequestIsBack()
        {
            var crm = XrmMockup365.GetInstance(rollbackSettings);
            var admin = crm.GetAdminService();
            var email = new EntityReference(Email.EntityLogicalName, admin.Create(new Email { Subject = "With a file" }));
            var data = Encoding.UTF8.GetBytes("Hello, World!");
            var fileId = UploadFile(admin, email, data);

            Assert.Throws<InvalidPluginExecutionException>(() => admin.Update(new Email(email.Id) { Subject = "DeleteFileThenRefuse" }));

            var stored = admin.Retrieve(email.LogicalName, email.Id, new ColumnSet("subject", "descriptionblobid"));
            Assert.Equal("With a file", stored.GetAttributeValue<string>("subject"));
            Assert.Equal(fileId, stored.GetAttributeValue<Guid>("descriptionblobid"));
            Assert.Equal(data, DownloadFile(admin, email));
        }

        [Fact]
        public void TestFileDeletedInAFailedTransactionIsBack()
        {
            // ExecuteTransaction is atomic whatever the setting.
            var crm = XrmMockup365.GetInstance(noRollbackSettings);
            var admin = crm.GetAdminService();
            var email = new EntityReference(Email.EntityLogicalName, admin.Create(new Email { Subject = "With a file" }));
            var data = Encoding.UTF8.GetBytes("Hello, World!");
            var fileId = UploadFile(admin, email, data);

            var transaction = new ExecuteTransactionRequest { Requests = new OrganizationRequestCollection() };
            transaction.Requests.Add(new DeleteFileRequest { FileId = fileId });
            transaction.Requests.Add(new CreateRequest { Target = new Contact { FirstName = "RefuseMePostOp" } });
            Assert.ThrowsAny<Exception>(() => admin.Execute(transaction));

            Assert.Equal(fileId, admin.Retrieve(email.LogicalName, email.Id, new ColumnSet("descriptionblobid")).GetAttributeValue<Guid>("descriptionblobid"));
            Assert.Equal(data, DownloadFile(admin, email));
        }

        [Fact]
        public void TestWithoutTheSettingTheRefusedRecordStays()
        {
            var crm = XrmMockup365.GetInstance(noRollbackSettings);
            var admin = crm.GetAdminService();

            Assert.Throws<InvalidPluginExecutionException>(() => admin.Create(new Contact { FirstName = "RefuseMePostOp" }));

            Assert.Equal(1, ContactCount(admin));
        }
    }
}
