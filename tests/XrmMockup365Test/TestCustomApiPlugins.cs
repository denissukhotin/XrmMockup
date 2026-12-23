using DG.Some.Namespace;
using DG.Tools.XrmMockup;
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
                        s.CustomApiPlugins = new[] { Tuple.Create("new_PlainEcho", typeof(PlainCustomApiPlugin)) });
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

        [Fact]
        public void TestTypeThatIsNotAPluginIsRefused()
        {
            var broken = SettingsVariant.Of(settings, s =>
                s.CustomApiPlugins = new[] { Tuple.Create("new_Broken", typeof(string)) });

            Assert.Throws<MockupException>(() => XrmMockup365.GetInstance(broken));
        }
    }
}
