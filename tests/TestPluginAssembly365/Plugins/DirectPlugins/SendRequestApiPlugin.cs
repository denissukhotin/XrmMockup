using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// A Custom API that sends the request it is given, so a test can see what a request does when a plugin sends
    /// it. Named in XrmMockupSettings.CustomApiPlugins by the tests.
    /// </summary>
    public class SendRequestApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));

            factory.CreateOrganizationService(context.UserId).Execute((OrganizationRequest)context.InputParameters["Request"]);
        }
    }
}
