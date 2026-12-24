using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using System;
using System.Linq;
using Xunit;
using ExecutionMode = XrmPluginCore.Enums.ExecutionMode;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// A plugin refuses a request another plugin sent: the sender gets a fault, as from Dataverse, and the caller from
    /// outside the plugin's own exception.
    /// </summary>
    public class TestNestedRefusal : IClassFixture<XrmMockupFixture>
    {
        private const string Refusal = "The contact is refused after it was written.";

        private static readonly object settingsLock = new object();
        private static XrmMockupSettings settings;

        private readonly IOrganizationService admin;

        public TestNestedRefusal(XrmMockupFixture fixture)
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
                                Mode = (int)ExecutionMode.Synchronous,
                            }
                        }).ToArray();
                        s.CustomApiPlugins = new[]
                        {
                            Tuple.Create("new_SendRequest", typeof(SendRequestApiPlugin)),
                            Tuple.Create("new_ReportRefusal", typeof(ReportRefusalApiPlugin)),
                        };
                    });
                }
            }

            admin = XrmMockup365.GetInstance(settings).GetAdminService();
        }

        private static OrganizationRequest Through(string api, OrganizationRequest request) =>
            new OrganizationRequest(api) { ["Request"] = request };

        private static OrganizationRequest RefusedCreate() => new CreateRequest { Target = new Contact { FirstName = "RefuseMePostOp" } };

        private string MessageOutside(OrganizationRequest request) =>
            Assert.Throws<InvalidPluginExecutionException>(() => admin.Execute(request)).Message;

        [Fact]
        public void TestTheSendingPluginGetsAFaultWithTheMessage()
        {
            var expected = $"Fault: {Refusal} Detail: {Refusal}";

            Assert.Equal(expected, MessageOutside(Through("new_ReportRefusal", RefusedCreate())));
            Assert.Equal(expected, MessageOutside(Through("new_ReportRefusal", Through("new_SendRequest", RefusedCreate()))));
        }

        [Fact]
        public void TestTheCallerOutsideGetsTheRefusalNoPluginHandled()
        {
            Assert.Equal(Refusal, MessageOutside(RefusedCreate()));
            Assert.Equal(Refusal, MessageOutside(Through("new_SendRequest", Through("new_SendRequest", RefusedCreate()))));
        }
    }
}
