using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using Xunit;
using ExecutionMode = XrmPluginCore.Enums.ExecutionMode;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// Asynchronous plugins on the writes of a Custom API: they run when the request from outside ends, and not at all
    /// when it is undone.
    /// </summary>
    public class TestAsyncPluginsInCustomApi : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings settings;

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestAsyncPluginsInCustomApi(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (settings == null)
                {
                    settings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.IPluginMetadata = s.IPluginMetadata.Concat(new[]
                        {
                            new MetaPlugin
                            {
                                PluginTypeAssemblyName = "TestPluginAssembly365",
                                AssemblyName = typeof(ContactRefuseInPostOp).FullName,
                                MessageName = "Create",
                                PrimaryEntity = "contact",
                                Rank = 100,
                                Stage = 40,
                                Mode = (int)ExecutionMode.Asynchronous,
                            }
                        }).ToArray();
                        s.CustomApiPlugins = new[]
                        {
                            Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)),
                            Tuple.Create("new_CreateThenRefuse", typeof(CreateThenRefuseApiPlugin)),
                        };
                        s.RollbackFailedRequests = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(settings);
            admin = crm.GetAdminService();
        }

        // The asynchronous step and the APIs, in the order they ended.
        private string[] Runs() => crm.PluginTraceLog
            .Where(l => l.TypeName == typeof(SendRequestApiPlugin).FullName ||
                l.TypeName == typeof(ContactRefuseInPostOp).FullName && l.Mode == ExecutionMode.Asynchronous)
            .Select(l => l.TypeName.Split('.').Last()).ToArray();

        private static OrganizationRequest Sending(OrganizationRequest request) =>
            new OrganizationRequest("new_SendRequest") { ["Request"] = request };

        private static OrganizationRequest CreateContact() => new CreateRequest { Target = new Contact { FirstName = "New" } };

        [Fact]
        public void TestTheyRunBeforeTheApiReturns()
        {
            admin.Execute(Sending(CreateContact()));

            Assert.Equal(new[] { nameof(SendRequestApiPlugin), nameof(ContactRefuseInPostOp) }, Runs());
        }

        [Fact]
        public void TestTheyWaitForTheOuterApiWhenAnApiCallsAnother()
        {
            admin.Execute(Sending(Sending(CreateContact())));

            Assert.Equal(new[] { nameof(SendRequestApiPlugin), nameof(SendRequestApiPlugin), nameof(ContactRefuseInPostOp) }, Runs());
        }

        [Fact]
        public void TestTheyDoNotRunForWritesThatWereUndone()
        {
            Assert.Throws<InvalidPluginExecutionException>(() =>
                admin.Execute(new OrganizationRequest("new_CreateThenRefuse") { ["Record"] = new Contact { FirstName = "Undone" } }));

            Assert.Empty(admin.RetrieveMultiple(new QueryExpression(Contact.EntityLogicalName)).Entities);
            admin.Execute(CreateContact());
            Assert.Equal(new[] { nameof(ContactRefuseInPostOp) }, Runs());
        }
    }
}
