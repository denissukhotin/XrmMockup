using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace DG.Some.Namespace
{
    /// <summary>
    /// On an email whose subject becomes "DeleteFileThenRefuse": deletes the file of its description column, then
    /// refuses the update. Registered only by the tests of XrmMockupSettings.RollbackFailedRequests.
    /// </summary>
    public class EmailDeleteFileThenRefuse : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var email = context.InputParameters["Target"] as Entity;
            if (email == null || email.GetAttributeValue<string>("subject") != "DeleteFileThenRefuse")
            {
                return;
            }

            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(context.UserId);

            var stored = service.Retrieve(email.LogicalName, email.Id, new ColumnSet("descriptionblobid"));
            service.Execute(new DeleteFileRequest { FileId = stored.GetAttributeValue<Guid>("descriptionblobid") });

            throw new InvalidPluginExecutionException("The email is refused after its file was deleted.");
        }
    }
}
