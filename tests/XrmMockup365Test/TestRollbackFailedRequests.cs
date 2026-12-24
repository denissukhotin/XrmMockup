using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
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

        private static readonly CopyCounter copies = new CopyCounter();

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
                        s.CustomApiPlugins = new[] { Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)) };
                        s.LoggerFactory = copies;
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

        private static CreateMultipleRequest CreateContacts(params string[] firstNames) => new CreateMultipleRequest
        {
            Targets = new EntityCollection(firstNames.Select(n => (Entity)new Contact { FirstName = n }).ToList()) { EntityName = Contact.EntityLogicalName }
        };

        private static OrganizationRequest SentByAPlugin(OrganizationRequest request) =>
            new OrganizationRequest("new_SendRequest") { ["Request"] = request };

        private static ExecuteTransactionRequest InATransaction(params OrganizationRequest[] requests)
        {
            var transaction = new ExecuteTransactionRequest { Requests = new OrganizationRequestCollection() };
            transaction.Requests.AddRange(requests);
            return transaction;
        }

        public static IEnumerable<object[]> OutsideRequests()
        {
            yield return new object[] { "Create", new CreateRequest { Target = new Contact { FirstName = "1" } } };
            yield return new object[] { "CreateMultiple", CreateContacts("1", "2") };
            yield return new object[] { "a plugin's CreateMultiple", SentByAPlugin(CreateContacts("1", "2")) };
            yield return new object[] { "a transaction of two CreateMultiple", InATransaction(CreateContacts("1"), CreateContacts("2")) };
            yield return new object[] { "a plugin's transaction", SentByAPlugin(InATransaction(CreateContacts("1"), CreateContacts("2"))) };
        }

        [Theory]
        [MemberData(nameof(OutsideRequests))]
        public void TestDataIsCopiedOncePerRequestFromOutside(string name, OrganizationRequest request)
        {
            var admin = XrmMockup365.GetInstance(rollbackSettings).GetAdminService();

            copies.Count = 0;
            admin.Execute(request);

            Assert.True(copies.Count == 1, $"{name}: {copies.Count} copies");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TestRecordRefusedInABulkRequestOfAPluginLeavesNothing(bool inATransaction)
        {
            var admin = XrmMockup365.GetInstance(rollbackSettings).GetAdminService();
            OrganizationRequest request = CreateContacts("Written before", "RefuseMePostOp");

            Assert.ThrowsAny<Exception>(() => admin.Execute(SentByAPlugin(inATransaction ? InATransaction(request) : request)));

            Assert.Equal(0, ContactCount(admin));
        }

        [Fact]
        public void TestRequestRefusedInExecuteMultipleIsUndoneOnItsOwn()
        {
            var admin = XrmMockup365.GetInstance(rollbackSettings).GetAdminService();
            var batch = new ExecuteMultipleRequest
            {
                Settings = new ExecuteMultipleSettings { ContinueOnError = true, ReturnResponses = true },
                Requests = new OrganizationRequestCollection
                {
                    new CreateRequest { Target = new Contact { FirstName = "Kept" } },
                    new CreateRequest { Target = new Contact { FirstName = "RefuseMePostOp" } },
                    CreateContacts("Written before", "RefuseMePostOp"),
                }
            };

            var response = (ExecuteMultipleResponse)admin.Execute(batch);

            Assert.Equal(new[] { false, true, true }, response.Responses.Select(r => r.Fault != null));
            var contact = Assert.Single(admin.RetrieveMultiple(new QueryExpression(Contact.EntityLogicalName) { ColumnSet = new ColumnSet("firstname") }).Entities);
            Assert.Equal("Kept", contact.GetAttributeValue<string>("firstname"));
        }

        [Fact]
        public void TestAMemberAddedToATeamAfterARefusalHasTheRightsOfTheTeam()
        {
            var crm = XrmMockup365.GetInstance(rollbackSettings);
            var admin = crm.GetAdminService();
            Assert.Throws<InvalidPluginExecutionException>(() => admin.Create(new Contact { FirstName = "RefuseMePostOp" }));

            var user = crm.CreateUser(admin, crm.RootBusinessUnit, crm.GetSecurityRole("XrmMockup Test No Contact Access").RoleId);
            var team = crm.CreateTeam(admin, crm.RootBusinessUnit, crm.GetSecurityRole("XrmMockup Test User").RoleId).ToEntityReference();
            crm.AddUsersToTeam(team, user.ToEntityReference());
            var ofTheTeam = admin.Create(new Contact { FirstName = "Of the team", OwnerId = team });

            var found = crm.CreateOrganizationService(user.Id).RetrieveMultiple(new QueryExpression(Contact.EntityLogicalName)).Entities;

            Assert.Equal(ofTheTeam, Assert.Single(found).Id);
        }

        /// <summary>Counts the copies of all data, which are announced in the log.</summary>
        private sealed class CopyCounter : ILoggerFactory, ILogger
        {
            public int Count { get; set; }

            public ILogger CreateLogger(string categoryName) => this;
            public void AddProvider(ILoggerProvider provider) { }
            public void Dispose() { }
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                if (formatter(state, exception).StartsWith("Copying all data")) Count++;
            }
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
