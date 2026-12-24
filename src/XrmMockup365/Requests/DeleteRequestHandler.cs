using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using System.Linq;
using Microsoft.Crm.Sdk.Messages;
using System.ServiceModel;
using Microsoft.Xrm.Sdk.Metadata;
using DG.Tools.XrmMockup.Database;
using DG.Tools.XrmMockup.Internal;

namespace DG.Tools.XrmMockup {
    internal class DeleteRequestHandler : RequestHandler {
        internal DeleteRequestHandler(Core core, XrmDb db, MetadataSkeleton metadata, Security security) : base(core, db, metadata, security, "Delete") {}

        internal override void CheckSecurity(OrganizationRequest orgRequest, EntityReference userRef)
        {
            var request = MakeRequest<DeleteRequest>(orgRequest);
            var casSelection = new CascadeSelection() { delete = true };
            var entity = core.GetDbEntityWithRelatedEntities(request.Target, EntityRole.Referenced, userRef, casSelection);
            if (entity == null)
            {
                throw new FaultException($"{request.Target.LogicalName} with Id '{request.Target.Id}' does not exist");
            }
            if (!security.HasPermission(entity, AccessRights.DeleteAccess, userRef))
            {
                throw new FaultException($"You do not have permission to access entity '{request.Target.LogicalName}' for delete");
            }
        }

        internal override OrganizationResponse Execute(OrganizationRequest orgRequest, EntityReference userRef) {
            throw new MockupException("A delete is executed with its pipeline context.");
        }

        internal override OrganizationResponse Execute(OrganizationRequest orgRequest, EntityReference userRef, ExecutionPipelineContext context) {
            var request = MakeRequest<DeleteRequest>(orgRequest);
            var casSelection = new CascadeSelection() { delete = true };
            // All related records count, also those the user cannot read.
            var entity = core.GetDbEntityWithRelatedEntities(request.Target, EntityRole.Referenced, core.AdminUserRef, casSelection);
            if (entity == null) {
                throw new FaultException($"{request.Target.LogicalName} with Id '{request.Target.Id}' does not exist");
            }

            if (entity != null) {
                CheckRestrictedDelete(entity);

                foreach (var relatedEntities in entity.RelatedEntities) {
                    var relationshipMeta = metadata.EntityMetadata.GetMetadata(entity.LogicalName).OneToManyRelationships.FirstOrDefault(r => r.SchemaName == relatedEntities.Key.SchemaName);

                    if (relationshipMeta == null)
                    {
                        continue;
                    }
                    switch (relationshipMeta.CascadeConfiguration.Delete) {
                        case CascadeType.Cascade:
                            foreach (var relatedEntity in relatedEntities.Value.Entities.Where(e => StillLinked(e, relationshipMeta, entity))) {
                                var req = new DeleteRequest {
                                    Target = new EntityReference(relatedEntity.LogicalName, relatedEntity.Id)
                                };
                                core.ExecuteOnRelatedRecord(req, context);
                            }
                            break;
                        case CascadeType.RemoveLink:
                            foreach (var relatedEntity in relatedEntities.Value.Entities.Where(e => StillLinked(e, relationshipMeta, entity))) {
                                var req = new UpdateRequest {
                                    Target = new Entity(relatedEntity.LogicalName, relatedEntity.Id) {
                                        [relationshipMeta.ReferencingAttribute] = null
                                    }
                                };
                                core.ExecuteOnRelatedRecord(req, context, checkAccess: false);
                            }
                            break;
                    }
                }

                db.Delete(entity);
            }

            return new DeleteResponse();
        }

        // Comes before any change to the related records.
        private void CheckRestrictedDelete(Entity entity) {
            var restricting = metadata.EntityMetadata.GetMetadata(entity.LogicalName).OneToManyRelationships
                .FirstOrDefault(r => r.CascadeConfiguration.Delete == CascadeType.Restrict && entity.RelatedEntities.Any(e => e.Key.SchemaName == r.SchemaName));
            if (restricting == null) return;

            var trace = core.ServiceFactory.GetService<ITracingService>();
            trace.Trace($"Delete restricted for {restricting.SchemaName} when trying to delete {entity.LogicalName} with id {entity.Id}");
            throw new FaultException("The object you tried to delete is associated with another object and cannot be deleted.");
        }

        // The plugins that ran for other related records may have deleted this one or changed its link.
        private bool StillLinked(Entity related, OneToManyRelationshipMetadata relationship, Entity target) {
            var current = db.GetEntityOrNull(related.ToEntityReference());
            return current != null && current.Attributes.TryGetValue(relationship.ReferencingAttribute, out var link) &&
                link != null && Utility.GetGuidFromReference(link) == target.Id;
        }
    }
}
