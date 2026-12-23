using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// A Custom API implemented by a plain IPlugin without any registration of its own, as when the Custom API and
    /// its plugin type are only linked in the environment. Named in XrmMockupSettings.CustomApiPlugins by the tests.
    /// </summary>
    public class PlainCustomApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));

            context.OutputParameters["Echo"] = context.InputParameters["Text"];
        }
    }
}
