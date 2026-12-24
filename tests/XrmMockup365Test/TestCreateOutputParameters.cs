using DG.Some.Namespace;
using DG.Tools.XrmMockup;
using DG.XrmFramework.BusinessDomain.ServiceContext;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DG.XrmMockupTest
{
    /// <summary>The id of the new record in the output parameters of a step on Create.</summary>
    public class TestCreateOutputParameters : IClassFixture<XrmMockupFixture>
    {
        private static readonly object settingsLock = new object();
        private static XrmMockupSettings traceSettings;

        private readonly XrmMockup365 crm;
        private readonly IOrganizationService admin;

        public TestCreateOutputParameters(XrmMockupFixture fixture)
        {
            lock (settingsLock)
            {
                if (traceSettings == null)
                {
                    traceSettings = SettingsVariant.Of(fixture.Settings, s =>
                    {
                        s.IPluginMetadata = s.IPluginMetadata.Concat(new[] { CreateStep(20, 0), CreateStep(40, 0), CreateStep(40, 1) }).ToArray();
                        s.DataverseBulkPipeline = true;
                    });
                }
            }

            crm = XrmMockup365.GetInstance(traceSettings);
            admin = crm.GetAdminService();
        }

        private static MetaPlugin CreateStep(int stage, int mode) => new MetaPlugin
        {
            PluginTypeAssemblyName = "TestPluginAssembly365",
            AssemblyName = typeof(ContextTracePlugin).FullName,
            MessageName = "Create",
            PrimaryEntity = "ctx_child",
            Rank = 1,
            Stage = stage,
            Mode = mode,
        };

        // The outputs each run of the step traced, in the order of the runs: before the write, after it and asynchronous.
        private List<string> Outputs() =>
            crm.PluginTraceLog.Where(l => l.TypeName == typeof(ContextTracePlugin).FullName)
                .Select(l => string.Join(";", l.MessageBlock.Where(m => m.StartsWith("Output")))).ToList();

        [Fact]
        public void TestPostOperationStepsFindTheIdOfTheNewRecord()
        {
            var id = admin.Create(new ctx_child { ctx_Name = "New" });

            Assert.Equal(new[] { "", $"Output id: {id}", $"Output id: {id}" }, Outputs());
        }

        [Fact]
        public void TestEachRecordOfABulkCreateHasItsOwnId()
        {
            var ids = ((CreateMultipleResponse)admin.Execute(new CreateMultipleRequest
            {
                Targets = new EntityCollection(new Entity[] { new ctx_child { ctx_Name = "1" }, new ctx_child { ctx_Name = "2" } }) { EntityName = ctx_child.EntityLogicalName }
            })).Ids;

            Assert.Equal(2, ids.Distinct().Count());
            Assert.All(ids, id => Assert.Equal(2, Outputs().Count(t => t == $"Output id: {id}")));
        }
    }
}
