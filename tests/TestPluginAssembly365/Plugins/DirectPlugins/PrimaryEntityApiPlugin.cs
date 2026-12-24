using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// A Custom API that answers with the record it is called on, as its execution context names it. Named in
    /// XrmMockupSettings.CustomApiPlugins by the tests.
    /// </summary>
    public class PrimaryEntityApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));

            context.OutputParameters["PrimaryEntityName"] = context.PrimaryEntityName;
            context.OutputParameters["PrimaryEntityId"] = context.PrimaryEntityId;
        }
    }
}
