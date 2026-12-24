using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// Writes what its execution context tells it to the trace, one line each, so a test can read it in the plugin
    /// trace log. Registered only by the tests that need it.
    /// </summary>
    public class ContextTracePlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var trace = (ITracingService)serviceProvider.GetService(typeof(ITracingService));

            foreach (var output in context.OutputParameters)
                trace.Trace($"Output {output.Key}: {output.Value}");

            for (var parent = context.ParentContext; parent != null; parent = parent.ParentContext)
                trace.Trace($"Parent: {parent.MessageName} {parent.PrimaryEntityName} {parent.PrimaryEntityId}");
        }
    }
}
