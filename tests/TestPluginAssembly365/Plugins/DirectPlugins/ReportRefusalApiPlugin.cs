using Microsoft.Xrm.Sdk;
using System;
using System.ServiceModel;

namespace DG.Some.Namespace
{
    /// <summary>
    /// A Custom API that sends the request it is given and refuses with the fault it gets back. Named in
    /// XrmMockupSettings.CustomApiPlugins by the tests.
    /// </summary>
    public class ReportRefusalApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));

            try
            {
                factory.CreateOrganizationService(context.UserId).Execute((OrganizationRequest)context.InputParameters["Request"]);
            }
            catch (FaultException<OrganizationServiceFault> fault)
            {
                throw new InvalidPluginExecutionException($"Fault: {fault.Message} Detail: {fault.Detail.Message}");
            }
        }
    }
}
