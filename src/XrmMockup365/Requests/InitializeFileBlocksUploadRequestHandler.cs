using Microsoft.Xrm.Sdk;
using Microsoft.Crm.Sdk.Messages;
using DG.Tools.XrmMockup.Database;
using System;
using System.ServiceModel;

namespace DG.Tools.XrmMockup
{
    internal sealed class InitializeFileBlocksUploadRequestHandler : RequestHandler
    {
        internal InitializeFileBlocksUploadRequestHandler(Core core, XrmDb db, MetadataSkeleton metadata, Security security)
            : base(core, db, metadata, security, "InitializeFileBlocksUpload") { }

        /// <summary>The file becomes the value of a column of the record, so the caller needs Write on the record.</summary>
        internal override void CheckSecurity(OrganizationRequest orgRequest, EntityReference userRef)
        {
            CheckWriteAccess(db, security, MakeRequest<InitializeFileBlocksUploadRequest>(orgRequest).Target, userRef);
        }

        internal static void CheckWriteAccess(XrmDb db, Security security, EntityReference target, EntityReference userRef)
        {
            if (!security.HasPermission(db.GetEntity(target), AccessRights.WriteAccess, userRef))
                throw new FaultException($"Trying to store a file in entity '{target.LogicalName}'" +
                                         $", but calling user with id '{userRef.Id}' does not have write access for that entity");
        }

        internal override OrganizationResponse Execute(OrganizationRequest orgRequest, EntityReference userRef)
        {
            var request = MakeRequest<InitializeFileBlocksUploadRequest>(orgRequest);

            if (!db.IsValidEntity("fileattachment"))
            {
                throw new MockupException(
                    "File operations require the 'fileattachment' entity, which is not present in the loaded metadata. " +
                    "Regenerate your metadata so it includes 'fileattachment' (it is one of the metadata generator's default entities).");
            }

            var token = Guid.NewGuid().ToString();
            var fileAttachmentId = Guid.NewGuid();

            // Create the fileattachment entity in the database
            var fileAttachment = new Entity("fileattachment", fileAttachmentId);
            fileAttachment["filename"] = request.FileName;
            fileAttachment["regardingfieldname"] = request.FileAttributeName;
            fileAttachment["objectid"] = request.Target;
            db.Add(fileAttachment);

            var session = new FileUploadSession
            {
                FileAttachmentId = fileAttachmentId,
                FileName = request.FileName,
                Target = request.Target,
                FileAttributeName = request.FileAttributeName,
                CreatedOn = DateTime.UtcNow
            };

            core.FileBlockStore.StartUpload(token, session);

            var resp = new InitializeFileBlocksUploadResponse();
            resp.Results["FileContinuationToken"] = token;
            return resp;
        }
    }
}
