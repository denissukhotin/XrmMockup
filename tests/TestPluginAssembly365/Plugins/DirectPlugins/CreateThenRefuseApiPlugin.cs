using Microsoft.Xrm.Sdk;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// A Custom API that creates the record it is given and then refuses. Named in XrmMockupSettings.CustomApiPlugins
    /// by the tests.
    /// </summary>
    public class CreateThenRefuseApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));

            factory.CreateOrganizationService(context.UserId).Create((Entity)context.InputParameters["Record"]);
            throw new InvalidPluginExecutionException("Refused after the record was created.");
        }
    }
}
