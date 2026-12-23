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

            // Dataverse also answers the base interface; plugin base classes use it to read OperationCreatedOn.
            var executionContext = (IExecutionContext)serviceProvider.GetService(typeof(IExecutionContext));

            context.OutputParameters["Echo"] = context.InputParameters["Text"];
            context.OutputParameters["HasExecutionContext"] = executionContext != null;
        }
    }
}
