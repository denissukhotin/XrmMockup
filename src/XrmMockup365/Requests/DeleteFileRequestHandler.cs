using Microsoft.Xrm.Sdk;
using Microsoft.Crm.Sdk.Messages;
using DG.Tools.XrmMockup.Database;
using System.ServiceModel;

namespace DG.Tools.XrmMockup
{
    internal sealed class DeleteFileRequestHandler : RequestHandler
    {
        internal DeleteFileRequestHandler(Core core, XrmDb db, MetadataSkeleton metadata, Security security)
            : base(core, db, metadata, security, "DeleteFile") { }

        internal override OrganizationResponse Execute(OrganizationRequest orgRequest, EntityReference userRef)
        {
            var request = MakeRequest<DeleteFileRequest>(orgRequest);

            var file = core.FileBlockStore.RemoveCommittedFile(request.FileId);
            if (file is null)
                throw new FaultException($"No file with id '{request.FileId}' exists.");

            // The file column of the record no longer holds a file.
            var target = db.GetEntityOrNull(file.Target);
            if (target != null && target.Contains(file.FileAttributeName))
            {
                target[file.FileAttributeName] = null;
                db.Update(target);
            }

            // Nor does the attachment row behind it exist any longer.
            var attachment = new EntityReference("fileattachment", request.FileId);
            if (db.IsValidEntity("fileattachment") && db.GetEntityOrNull(attachment) != null)
            {
                db.Delete(db.GetEntity(attachment));
            }

            return new DeleteFileResponse();
        }
    }
}
