using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// Refuses to change a record whose pre-image holds the text "Locked". Registered only by the tests that need it.
    /// </summary>
    public class RefuseLockedRecordPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));

            if (context.PreEntityImages["PreImage"].Attributes.Values.Contains("Locked"))
                throw new InvalidPluginExecutionException("The record is locked.");
        }
    }
}
