using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using System;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// XrmMockupSettings.CustomApiPlugins: Custom APIs implemented by plain IPlugin classes, named in the settings.
    /// </summary>
    public class TestCustomApiPlugins : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings settings;

        public TestCustomApiPlugins(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (settings == null)
                {
                    settings = SettingsVariant.Of(fixture.Settings, s =>
                        s.CustomApiPlugins = new[]
                        {
                            Tuple.Create("new_PlainEcho", typeof(PlainCustomApiPlugin)),
                            Tuple.Create("new_PrimaryEntity", typeof(PrimaryEntityApiPlugin)),
                        });
                }
            }
        }

        [Fact]
        public void TestPlainPluginRunsUnderItsCustomApiName()
        {
            var crm = XrmMockup365.GetInstance(settings);

            var response = crm.GetAdminService().Execute(new OrganizationRequest("new_PlainEcho") { ["Text"] = "hello" });

            Assert.Equal("hello", response.Results["Echo"]);
        }

        [Fact]
        public void TestPluginGetsTheBaseExecutionContext()
        {
            var crm = XrmMockup365.GetInstance(settings);

            var response = crm.GetAdminService().Execute(new OrganizationRequest("new_PlainEcho") { ["Text"] = "hello" });

            Assert.True((bool)response.Results["HasExecutionContext"]);
        }

        [Fact]
        public void TestApisOfBaseTypesStillRun()
        {
            var crm = XrmMockup365.GetInstance(settings);

            var response = crm.GetAdminService().Execute(new OrganizationRequest("dg_CreateAccount") { ["Name"] = "TestAccount" });

            Assert.Equal("TestAccount", response.Results["Name"]);
        }

        [Theory]
        [InlineData("new_PrimaryEntity")]
        [InlineData("dg_AccountBoundApi")]
        public void TestApiBoundToATableKnowsTheRecordItIsCalledOn(string api)
        {
            var admin = XrmMockup365.GetInstance(settings).GetAdminService();
            var account = new EntityReference(Account.EntityLogicalName, admin.Create(new Account { Name = "Called on" }));

            var response = admin.Execute(new OrganizationRequest(api) { ["Target"] = account });

            Assert.Equal(Account.EntityLogicalName, response.Results["PrimaryEntityName"]);
            Assert.Equal(account.Id, response.Results["PrimaryEntityId"]);
        }

        [Fact]
        public void TestApiBoundToNoTableHasNoRecord()
        {
            var admin = XrmMockup365.GetInstance(settings).GetAdminService();
            var account = new EntityReference(Account.EntityLogicalName, admin.Create(new Account { Name = "Only a parameter" }));

            var response = admin.Execute(new OrganizationRequest("dg_UnboundTargetApi") { ["Target"] = account });

            Assert.Null(response.Results["PrimaryEntityName"]);
            Assert.Equal(Guid.Empty, response.Results["PrimaryEntityId"]);
        }

        [Fact]
        public void TestTypeThatIsNotAPluginIsRefused()
        {
            var broken = SettingsVariant.Of(settings, s =>
                s.CustomApiPlugins = new[] { Tuple.Create("new_Broken", typeof(string)) });

            Assert.Throws<MockupException>(() => XrmMockup365.GetInstance(broken));
        }
    }
}
