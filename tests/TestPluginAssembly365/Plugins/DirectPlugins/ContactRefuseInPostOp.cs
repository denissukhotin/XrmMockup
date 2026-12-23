using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// Refuses a contact named "RefuseMePostOp" after the main operation has written it. Registered only by the
    /// tests of XrmMockupSettings.RollbackFailedRequests.
    /// </summary>
    public class ContactRefuseInPostOp : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var contact = context.InputParameters["Target"] as Entity;
            if (contact != null && contact.GetAttributeValue<string>("firstname") == "RefuseMePostOp")
            {
                throw new InvalidPluginExecutionException("The contact is refused after it was written.");
            }
        }
    }
}
