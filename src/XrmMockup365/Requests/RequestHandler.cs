using DG.Tools.XrmMockup.Database;
using DG.Tools.XrmMockup.Internal;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using System;
using System.Collections.Generic;
using System.Text;

namespace DG.Tools.XrmMockup {
    internal abstract class RequestHandler {
        protected Security security;
        protected Core core;
        protected XrmDb db;
        protected MetadataSkeleton metadata;
        internal string RequestName;

        internal RequestHandler(Core core, XrmDb db, MetadataSkeleton metadata, Security security, string RequestName) {
            this.security = security;
            this.core = core;
            this.db = db;
            this.metadata = metadata;
            this.RequestName = RequestName;
        }

        internal Boolean HandlesRequest(string RequestName) {
            return this.RequestName == RequestName;
        }
        abstract internal OrganizationResponse Execute(OrganizationRequest request, EntityReference userRef);

        /// <summary>
        /// Executes the main operation of a request in the pipeline. Overridden by handlers that carry the request
        /// out through other requests, which then go through the pipeline as sent by this one.
        /// </summary>
        virtual internal OrganizationResponse Execute(OrganizationRequest request, EntityReference userRef, ExecutionPipelineContext context)
        {
            return Execute(request, userRef);
        }

        /// <summary>Sends a request that carries out (a part of) the request of the given context.</summary>
        protected OrganizationResponse ExecuteFor(ExecutionPipelineContext context, OrganizationRequest request, EntityReference userRef)
        {
            var parent = core.GetMockupSettings().DataverseBulkPipeline ? context?.ParentPluginContext : null;
            return core.Execute(request, userRef, parent, context);
        }

        virtual internal void CheckSecurity(OrganizationRequest orgRequest, EntityReference userRef)
        {
        }
        virtual internal void InitializePreOperation(OrganizationRequest orgRequest, EntityReference userRef, Entity preImage = null)
        {
        }

        public static T MakeRequest<T>(OrganizationRequest req) where T : OrganizationRequest {
            var typedReq = Activator.CreateInstance<T>();
            if (req.RequestName != typedReq.RequestName) {
                throw new MockupException($"Incorrect request type made. The name '{req.RequestName}' does not match '{typedReq.RequestName}'.");
            }
            typedReq.Parameters = req.Parameters;
            return typedReq;
        }

    }
}
