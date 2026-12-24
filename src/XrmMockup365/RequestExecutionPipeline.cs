using DG.Tools.XrmMockup.Internal;
using XrmPluginCore.Enums;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Linq;
using System.ServiceModel;

namespace DG.Tools.XrmMockup
{
    /// <summary>
    /// Orchestrates the Dataverse request execution pipeline across its six stages:
    /// Setup → PreValidation → PreOperation → MainOperation → PostOperation → Extensions.
    ///
    /// Core provides infrastructure (DB, security, extensions).
    /// PluginManager and WorkflowManager drive what fires at each stage.
    /// </summary>
    internal class RequestExecutionPipeline
    {
        // Optional request parameter which is passed to plugins as a shared variable
        internal const string TagParameter = "tag";

        private readonly ICoreOperations core;
        private readonly PluginManager pluginManager;
        private readonly WorkflowManager workflowManager;

        public RequestExecutionPipeline(ICoreOperations core, PluginManager pluginManager, WorkflowManager workflowManager)
        {
            this.core = core;
            this.pluginManager = pluginManager;
            this.workflowManager = workflowManager;
        }

        public OrganizationResponse Execute(OrganizationRequest request, EntityReference userRef,
            PluginContext parentPluginContext, ExecutionPipelineContext sentBy = null)
        {
            return Execute(BuildPipelineContext(request, userRef, parentPluginContext), sentBy);
        }

        /// <summary>
        /// Executes an operation the platform performs by itself on a related record while it carries out another
        /// request. Its plugins see that request as their parent context and run at the depth of that request, since
        /// no plugin has sent the operation. Without <paramref name="checkAccess"/>, the user needs no access to the
        /// related record.
        /// </summary>
        public OrganizationResponse ExecuteOnRelatedRecord(OrganizationRequest request, ExecutionPipelineContext outer, bool checkAccess)
        {
            var ctx = BuildPipelineContext(request, outer.UserRef, outer.PluginContext, sentByPlugin: false);
            ctx.SkipAccessCheck = !checkAccess;
            return Execute(ctx);
        }

        private OrganizationResponse Execute(ExecutionPipelineContext ctx, ExecutionPipelineContext sentBy = null)
        {
            var request = ctx.Request;
            ReadCustomLogicBypass(ctx, sentBy);
            ctx.MergeSingleAndMultiple = !core.GetMockupSettings().DataverseBulkPipeline ||
                !IsBulkWrite(request) && (sentBy == null || !IsBulkWrite(sentBy.Request));
            ExecutePreValidationStage(ctx);
            ExecuteSecurityAndInit(ctx);
            ExecutePreOperationStage(ctx);
            ctx.Response = DispatchRequest(ctx);
            if (ctx.Response != null && string.IsNullOrEmpty(ctx.Response.ResponseName))
            {
                ctx.Response.ResponseName = request.RequestName;
            }
            ExecutePostOperationStage(ctx);
            ExecuteExtensionStage(ctx);
            return ctx.Response;
        }

        // ── Stage 1: build context ────────────────────────────────────────────────

        private ExecutionPipelineContext BuildPipelineContext(OrganizationRequest request, EntityReference userRef,
            PluginContext parentPluginContext, bool sentByPlugin = true)
        {
            core.HandleInternalPreOperations(request, userRef);

            var primaryRef = Mappings.GetPrimaryEntityReferenceFromRequest(request);

            var pluginContext = new PluginContext()
            {
                UserId = userRef.Id,
                InitiatingUserId = userRef.Id,
                MessageName = RequestNameToMessageName(request.RequestName),
                OperationCreatedOn = DateTime.UtcNow.Add(core.TimeOffset),
                Depth = 1,
                ExtensionDepth = 1,
                OrganizationName = core.OrganizationName,
                OrganizationId = core.OrganizationId,
                PrimaryEntityName = primaryRef?.LogicalName,
                IsPortalsClientCall = false,
                IsApplicationUser = false,
                AuthenticatedUserId = userRef.Id,
            };

            if (primaryRef != null)
            {
                var existingEntity = core.TryRetrieve(primaryRef);
                pluginContext.PrimaryEntityId = existingEntity == null ? Guid.Empty : existingEntity.Id;
            }
            else if (core.GetCustomApiBoundRecord(request) is EntityReference boundRecord)
            {
                pluginContext.PrimaryEntityName = boundRecord.LogicalName;
                pluginContext.PrimaryEntityId = core.TryRetrieve(boundRecord)?.Id ?? boundRecord.Id;
            }

            var inputParameters = core.HandlesCustomApi(request.RequestName)
                ? core.GetCustomApiInputParameters(request)
                : request.Parameters;
            foreach (var prop in inputParameters)
            {
                if (prop.Key == TagParameter)
                    pluginContext.SharedVariables[TagParameter] = prop.Value;
                else
                    pluginContext.InputParameters[prop.Key] = prop.Value;
            }

            if (parentPluginContext != null)
            {
                pluginContext.ParentContext = parentPluginContext;
                pluginContext.Depth = parentPluginContext.Depth + (sentByPlugin ? 1 : 0);
                pluginContext.ExtensionDepth = parentPluginContext.ExtensionDepth + (sentByPlugin ? 1 : 0);
                parentPluginContext.ExtensionDepth = pluginContext.ExtensionDepth;
            }

            pluginContext.BusinessUnitId = core.GetBusinessUnit(userRef).Id;

            var requestMessage = Mappings.RequestToEventOperation.TryGetValue(request.GetType(), out var eventOperation)
                ? eventOperation.ToString()
                : request.RequestName;

            var entityInfo = GetEntityInfo(request);

            var requestSettings = MockupExecutionContext.GetSettings(request);
            if (!requestSettings.SetUnsettableFields && (request is UpdateRequest || request is CreateRequest))
            {
                var entity = request is UpdateRequest
                    ? (request as UpdateRequest).Target
                    : (request as CreateRequest).Target;
                // Metadata taken from an environment without record ownership across business units marks the
                // owning business unit as not settable; the setting makes it settable, as it does in Dataverse.
                var namedBusinessUnit = core.GetMockupSettings().RecordOwnershipAcrossBusinessUnits
                    ? entity.GetAttributeValue<EntityReference>("owningbusinessunit")
                    : null;
                Utility.RemoveUnsettableAttributes(request.RequestName,
                    core.GetEntityMetadata(entity.LogicalName), entity);
                if (namedBusinessUnit != null)
                    entity["owningbusinessunit"] = namedBusinessUnit;
            }

            var entityCollection = entityInfo?.Item1 as EntityCollection;

            var preImage = core.TryRetrieve(primaryRef);
            if (preImage != null)
                primaryRef.Id = preImage.Id;

            // Populate IPluginExecutionContext4 pre-images collection for Multiple operations
            if (entityCollection != null)
            {
                pluginContext.PreEntityImagesCollection = entityCollection.Entities
                    .Select(e =>
                    {
                        var img = new EntityImageCollection();
                        var pre = e.Id != Guid.Empty ? core.TryRetrieve(e.ToEntityReference()) : null;
                        if (pre != null) img["PreImage"] = pre;
                        return img;
                    }).ToArray();
            }

            return new ExecutionPipelineContext
            {
                Request = request,
                UserRef = userRef,
                ParentPluginContext = parentPluginContext,
                Settings = requestSettings,
                PluginContext = pluginContext,
                RequestMessage = requestMessage,
                EntityInfo = entityInfo,
                PrimaryRef = primaryRef,
                EntityCollection = entityCollection,
                ShouldTrigger = requestSettings.TriggerProcesses && entityInfo != null,
                PreImage = preImage,
            };
        }

        /// <summary>
        /// Reads the optional parameters that skip custom logic. A request that carries out another one skips what
        /// that one skips; the privilege was checked there.
        /// https://learn.microsoft.com/power-apps/developer/data-platform/bypass-custom-business-logic
        /// </summary>
        private void ReadCustomLogicBypass(ExecutionPipelineContext ctx, ExecutionPipelineContext sentBy)
        {
            if (!core.GetMockupSettings().EnableCustomLogicBypass) return;

            var parameters = ctx.Request.Parameters;
            if (parameters.ContainsKey("BypassBusinessLogicExecutionStepIds"))
                throw new NotImplementedException("BypassBusinessLogicExecutionStepIds is not supported: plugin steps have no ids in XrmMockup.");

            var kinds = parameters.TryGetValue("BypassBusinessLogicExecution", out var logic) && logic is string names
                ? names.Split(',').Select(name => name.Trim()).ToArray()
                : new string[0];
            var bypassSync = kinds.Contains("CustomSync", StringComparer.OrdinalIgnoreCase);
            var bypassAsync = kinds.Contains("CustomAsync", StringComparer.OrdinalIgnoreCase);
            if (bypassSync || bypassAsync)
                core.RequirePrivilege(ctx.UserRef, "prvBypassCustomBusinessLogic");

            if (parameters.TryGetValue("BypassCustomPluginExecution", out var plugins) && plugins is bool bypassPlugins && bypassPlugins)
            {
                core.RequirePrivilege(ctx.UserRef, "prvBypassCustomPlugins");
                bypassSync = true;
            }

            ctx.BypassCustomSync = bypassSync || sentBy?.BypassCustomSync == true;
            ctx.BypassCustomAsync = bypassAsync || sentBy?.BypassCustomAsync == true;
        }

        // ── Stage 2: PreValidation (stage 10) ────────────────────────────────────

        private void ExecutePreValidationStage(ExecutionPipelineContext ctx)
        {
            if (!ctx.ShouldTrigger) return;

            pluginManager.TriggerSystem(ctx.RequestMessage, ExecutionStage.PreValidation,
                ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext);
            if (!ctx.BypassCustomSync)
                pluginManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PreValidation,
                    ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext, (_) => true,
                    mergeSingleAndMultiple: ctx.MergeSingleAndMultiple);
        }

        // ── Stage 3: security check + attribute initialisation ───────────────────

        private void ExecuteSecurityAndInit(ExecutionPipelineContext ctx)
        {
            var handler = core.RequestHandlers.FirstOrDefault(x => x.HandlesRequest(ctx.Request.RequestName));
            if (!ctx.SkipAccessCheck)
            {
                handler?.CheckSecurity(ctx.Request, ctx.UserRef);
                CheckExecutePrivilege(ctx);
            }
            handler?.InitializePreOperation(ctx.Request, ctx.UserRef, ctx.PreImage);
        }

        /// <summary>
        /// A Custom API can name a privilege its caller must hold, at any access level. The names are in the privilege
        /// catalog of the metadata; without a catalog nothing is checked.
        /// https://learn.microsoft.com/power-apps/developer/data-platform/custom-api
        /// </summary>
        private void CheckExecutePrivilege(ExecutionPipelineContext ctx)
        {
            if (!core.HandlesCustomApi(ctx.Request.RequestName)) return;

            var privilege = PrivilegeCatalogReader.Find(core.GetMockupSettings())?.ExecutePrivilegeOf(ctx.Request.RequestName);
            if (privilege != null)
                core.RequirePrivilege(ctx.UserRef, privilege);
        }

        // ── Stage 4: PreOperation (stage 20) ─────────────────────────────────────

        private void ExecutePreOperationStage(ExecutionPipelineContext ctx)
        {
            if (!ctx.ShouldTrigger) return;

            // Shared variables move to the parent context when transitioning stage 10 → stage 20
            ctx.PluginContext.ParentContext = ctx.PluginContext.Clone();
            ctx.PluginContext.SharedVariables.Clear();
            if (ctx.Request.Parameters.TryGetValue(TagParameter, out var tag))
                ctx.PluginContext.SharedVariables[TagParameter] = tag;

            if (!ctx.BypassCustomSync)
            {
                pluginManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PreOperation,
                    ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext,
                    p => p.GetExecutionOrder() == 0, mergeSingleAndMultiple: ctx.MergeSingleAndMultiple);

                if (ctx.Settings.TriggerWorkflows)
                    workflowManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PreOperation,
                        ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext);

                pluginManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PreOperation,
                    ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext,
                    p => p.GetExecutionOrder() != 0, mergeSingleAndMultiple: ctx.MergeSingleAndMultiple);
            }

            pluginManager.TriggerSystem(ctx.RequestMessage, ExecutionStage.PreOperation,
                ctx.EntityInfo.Item1, ctx.PreImage, null, ctx.PluginContext);
        }

        // ── Stage 5: main operation (stage 30) ───────────────────────────────────

        private OrganizationResponse DispatchRequest(ExecutionPipelineContext ctx)
        {
            var request = ctx.Request;
            var userRef = ctx.UserRef;

            if (request is AssignRequest assignRequest)
            {
                var targetEntity = core.TryRetrieve(assignRequest.Target);
                if (targetEntity?.GetAttributeValue<EntityReference>("ownerid") != assignRequest.Assignee)
                {
                    var req = new UpdateRequest
                    {
                        Target = new Entity(assignRequest.Target.LogicalName, assignRequest.Target.Id)
                    };
                    req.Target.Attributes["ownerid"] = assignRequest.Assignee;
                    core.Execute(req, userRef, ctx.ParentPluginContext, ctx);
                }
                return new AssignResponse();
            }

            if (request is SetStateRequest setstateRequest)
            {
                var targetEntity = core.TryRetrieve(setstateRequest.EntityMoniker);
                if (targetEntity?.GetAttributeValue<OptionSetValue>("statecode") != setstateRequest.State ||
                    targetEntity?.GetAttributeValue<OptionSetValue>("statuscode") != setstateRequest.Status)
                {
                    var req = new UpdateRequest
                    {
                        Target = new Entity(setstateRequest.EntityMoniker.LogicalName, setstateRequest.EntityMoniker.Id)
                    };
                    req.Target.Attributes["statecode"] = setstateRequest.State;
                    req.Target.Attributes["statuscode"] = setstateRequest.Status;
                    core.Execute(req, userRef, ctx.ParentPluginContext, ctx);
                }
                return new SetStateResponse();
            }

            if (workflowManager.GetActionDefaultNull(request.RequestName) != null)
                return core.ExecuteAction(request);

            if (core.HandlesCustomApi(request.RequestName))
                return core.ExecuteCustomApi(request, ctx.PluginContext);

            var handler = core.RequestHandlers.FirstOrDefault(x => x.HandlesRequest(request.RequestName));
            if (handler != null)
                return handler.Execute(request, userRef, ctx);

            if (core.IsExceptionFreeRequest(request.RequestName))
                return new OrganizationResponse();

            throw new NotImplementedException(
                $"Execute for the request '{request.RequestName}' has not been implemented yet.");
        }

        // ── Stage 6: PostOperation (stage 40) ────────────────────────────────────

        private void ExecutePostOperationStage(ExecutionPipelineContext ctx)
        {
            if (!ctx.ShouldTrigger)
            {
                RunAsyncJobs(ctx);
                return;
            }

            // Populate OutputParameters so plugins can read them: the id of a new record, the result of a retrieve
            if (ctx.Request is CreateRequest)
            {
                ctx.PluginContext.OutputParameters["id"] = (ctx.Response as CreateResponse)?.id;
            }
            else if (ctx.Request is RetrieveMultipleRequest)
            {
                ctx.PluginContext.OutputParameters["BusinessEntityCollection"] =
                    (ctx.Response as RetrieveMultipleResponse)?.EntityCollection;
            }
            else if (ctx.Request is RetrieveRequest)
            {
                ctx.PluginContext.OutputParameters["BusinessEntity"] =
                    core.TryRetrieve((ctx.Request as RetrieveRequest).Target);
            }

            // Populate IPluginExecutionContext4 post-images collection for Multiple operations
            if (ctx.EntityCollection != null)
            {
                // For CreateMultiple, the original entities may not have their Ids set.
                // Use the response Ids (from CreateMultipleResponse) when available.
                var responseIds = ctx.Response.Results.TryGetValue("Ids", out var idsObj)
                    ? idsObj as Guid[]
                    : null;

                ctx.PluginContext.PostEntityImagesCollection = ctx.EntityCollection.Entities
                    .Select((e, i) =>
                    {
                        var img = new EntityImageCollection();
                        var entityId = responseIds != null && i < responseIds.Length ? responseIds[i] : e.Id;
                        var post = entityId != Guid.Empty
                            ? core.TryRetrieve(new EntityReference(ctx.EntityCollection.EntityName ?? e.LogicalName, entityId))
                            : null;
                        if (post != null) img["PostImage"] = post;
                        return img;
                    }).ToArray();
            }

            ctx.SyncPostImage = core.TryRetrieve(ctx.PrimaryRef);
            if (ctx.SyncPostImage != null)
                ctx.SystemInjectedAttributes =
                    core.CopySystemAttributes(ctx.SyncPostImage, ctx.EntityInfo.Item1 as Entity);

            // Sync post-operation: system first, then user plugins ordered by ExecutionOrder, interleaved with workflows
            pluginManager.TriggerSystem(ctx.RequestMessage, ExecutionStage.PostOperation,
                ctx.EntityInfo.Item1, ctx.PreImage, ctx.SyncPostImage, ctx.PluginContext,
                ctx.SystemInjectedAttributes);

            if (!ctx.BypassCustomSync)
            {
                pluginManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PostOperation,
                    ctx.EntityInfo.Item1, ctx.PreImage, ctx.SyncPostImage, ctx.PluginContext,
                    p => p.GetExecutionOrder() == 0, ctx.SystemInjectedAttributes, mergeSingleAndMultiple: ctx.MergeSingleAndMultiple);

                if (ctx.Settings.TriggerWorkflows)
                    workflowManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PostOperation,
                        ctx.EntityInfo.Item1, ctx.PreImage, ctx.SyncPostImage, ctx.PluginContext,
                        ctx.SystemInjectedAttributes);

                pluginManager.TriggerSync(ctx.RequestMessage, ExecutionStage.PostOperation,
                    ctx.EntityInfo.Item1, ctx.PreImage, ctx.SyncPostImage, ctx.PluginContext,
                    p => p.GetExecutionOrder() != 0, ctx.SystemInjectedAttributes, mergeSingleAndMultiple: ctx.MergeSingleAndMultiple);
            }

            // Stage async work — re-fetch post-image so async jobs see the final committed state
            ctx.AsyncPostImage = core.TryRetrieve(ctx.PrimaryRef);
            if (!ctx.BypassCustomAsync)
            {
                pluginManager.StageAsync(ctx.RequestMessage, ExecutionStage.PostOperation,
                    ctx.EntityInfo.Item1, ctx.PreImage, ctx.AsyncPostImage, ctx.PluginContext,
                    ctx.SystemInjectedAttributes);

                if (ctx.Settings.TriggerWorkflows)
                    workflowManager.StageAsync(ctx.RequestMessage, ExecutionStage.PostOperation,
                        ctx.EntityInfo.Item1, ctx.PreImage, ctx.AsyncPostImage, ctx.PluginContext,
                        ctx.SystemInjectedAttributes);
            }

            RunAsyncJobs(ctx);

            if (ctx.Settings.TriggerWorkflows)
                workflowManager.ExecuteWaitingWorkflows(ctx.PluginContext);
        }

        /// <summary>
        /// Runs the async jobs that wait. They only fire at the top-level call, not from within a plugin; that call can
        /// also be a request on no record, as a Custom API whose plugin has written records.
        /// </summary>
        private void RunAsyncJobs(ExecutionPipelineContext ctx)
        {
            if (ctx.ParentPluginContext != null || !ctx.Settings.TriggerProcesses) return;

            pluginManager.TriggerAsyncWaitingJobs();

            if (ctx.Settings.TriggerWorkflows)
                workflowManager.TriggerAsync();
        }

        // ── Stage 7: MockupExtensions ─────────────────────────────────────────────

        private void ExecuteExtensionStage(ExecutionPipelineContext ctx)
        {
            if (!core.HasMockupExtensions) return;

            // Guard against infinite recursion when moving business units (8+ layers can occur)
            if (ctx.PluginContext.ExtensionDepth > 8)
            {
                throw new FaultException(
                    "This workflow job was canceled because the workflow that started it included an infinite loop." +
                    " Correct the workflow logic and try again.");
            }

            var service = core.CreateMockupService(ctx.UserRef.Id, ctx.PluginContext);
            switch (ctx.Request.RequestName)
            {
                case "Create":
                    var createResponse = (CreateResponse)ctx.Response;
                    var entityLogicalName = ((Entity)ctx.Request.Parameters["Target"]).LogicalName;
                    var reference = ctx.PrimaryRef ?? new EntityReference(entityLogicalName, createResponse.id);
                    core.TriggerExtension(service, ctx.Request, core.TryRetrieve(reference), null, ctx.UserRef);
                    break;
                case "Update":
                    core.TriggerExtension(service, ctx.Request, core.TryRetrieve(ctx.PrimaryRef), ctx.PreImage, ctx.UserRef);
                    break;
                case "Delete":
                    core.TriggerExtension(service, ctx.Request, null, ctx.PreImage, ctx.UserRef);
                    break;
            }
        }

        // ── Pure helpers ──────────────────────────────────────────────────────────

        // A bulk write runs the steps of its own message once for all records. The steps of the single message run
        // when the request for each record goes through the pipeline.
        internal static bool IsBulkWrite(OrganizationRequest request)
        {
            return request.RequestName == "CreateMultiple" || request.RequestName == "UpdateMultiple" || request.RequestName == "UpsertMultiple";
        }

        private static string RequestNameToMessageName(string requestName)
        {
            switch (requestName)
            {
                case "LoseOpportunity": return "Lose";
                case "WinOpportunity": return "Win";
                case "CloseQuote": return "Lose";
                case "WinQuote": return "Win";
                default: return requestName;
            }
        }

        private static Tuple<object, string, Guid> GetEntityInfo(OrganizationRequest request)
        {
            Mappings.EntityImageProperty.TryGetValue(request.GetType(), out string key);
            object obj = null;
            if (key != null)
                obj = request.Parameters[key];

            if (request is WinOpportunityRequest || request is LoseOpportunityRequest)
            {
                var close = request is WinOpportunityRequest
                    ? (request as WinOpportunityRequest).OpportunityClose
                    : (request as LoseOpportunityRequest).OpportunityClose;
                obj = close.GetAttributeValue<EntityReference>("opportunityid");
            }
            else if (request is WinQuoteRequest || request is CloseQuoteRequest)
            {
                var close = request is WinQuoteRequest
                    ? (request as WinQuoteRequest).QuoteClose
                    : (request as CloseQuoteRequest).QuoteClose;
                obj = close.GetAttributeValue<EntityReference>("quoteid");
            }
            else if (request is CloseIncidentRequest closeIncidentRequest)
            {
                obj = closeIncidentRequest.IncidentResolution?.GetAttributeValue<EntityReference>("incidentid");
            }
            else if (request is RetrieveMultipleRequest retrieveMultiple)
            {
                string entityName = null;
                switch (retrieveMultiple.Query)
                {
                    case FetchExpression fe:
                        entityName = XmlHandling.FetchXmlToQueryExpression(fe.Query).EntityName;
                        break;
                    case QueryExpression query:
                        entityName = query.EntityName;
                        break;
                    case QueryByAttribute qba:
                        entityName = qba.EntityName;
                        break;
                }

                if (entityName != null)
                    return new Tuple<object, string, Guid>(
                        new EntityReference { LogicalName = entityName, Id = Guid.Empty },
                        entityName, Guid.Empty);
            }

            if (obj is Entity entity)
                return new Tuple<object, string, Guid>(obj, entity.LogicalName, entity.Id);

            if (obj is EntityReference entityRef)
                return new Tuple<object, string, Guid>(obj, entityRef.LogicalName, entityRef.Id);

            if (obj is EntityCollection entityCollection)
                return new Tuple<object, string, Guid>(obj, entityCollection.EntityName, Guid.Empty);

            return null;
        }
    }
}
