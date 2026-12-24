namespace DG.Some.Namespace {
    using Microsoft.Xrm.Sdk;
    using XrmPluginCore;
    using XrmPluginCore.Enums;
    using DG.XrmFramework.BusinessDomain.ServiceContext;

    /// <summary>
    /// Custom API bound to the account table. Answers with the record its execution context names.
    /// Registered as dg_AccountBoundApi.
    /// </summary>
    public class AccountBoundApi : Plugin
    {
        public AccountBoundApi()
        {
            RegisterCustomAPI("AccountBoundApi", PrimaryEntityApi.Execute)
                .Bind<Account>(XrmPluginCore.Enums.BindingType.Entity)
                .AddResponseProperty("PrimaryEntityName", CustomApiParameterType.String)
                .AddResponseProperty("PrimaryEntityId", CustomApiParameterType.Guid);
        }
    }

    /// <summary>
    /// Custom API bound to no table, with a request parameter that happens to be called Target.
    /// Registered as dg_UnboundTargetApi.
    /// </summary>
    public class UnboundTargetApi : Plugin
    {
        public UnboundTargetApi()
        {
            RegisterCustomAPI("UnboundTargetApi", PrimaryEntityApi.Execute)
                .AddRequestParameter("Target", CustomApiParameterType.EntityReference)
                .AddResponseProperty("PrimaryEntityName", CustomApiParameterType.String)
                .AddResponseProperty("PrimaryEntityId", CustomApiParameterType.Guid);
        }
    }

    internal static class PrimaryEntityApi
    {
        internal static void Execute(LocalPluginContext localContext)
        {
            var context = localContext.PluginExecutionContext;
            context.OutputParameters["PrimaryEntityName"] = context.PrimaryEntityName;
            context.OutputParameters["PrimaryEntityId"] = context.PrimaryEntityId;
        }
    }
}
