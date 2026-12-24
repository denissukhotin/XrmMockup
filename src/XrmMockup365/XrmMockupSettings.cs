using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using Microsoft.Xrm.Sdk.Organization;
using System.Reflection;
#if DATAVERSE_SERVICE_CLIENT
using Azure.Core;
using Azure.Identity;
using DataverseConnection;
using DG.Tools.XrmMockup.Online;
#endif

namespace DG.Tools.XrmMockup
{
    /// <summary>
    /// Settings for XrmMockup instance
    /// </summary>
    public class XrmMockupSettings
    {
        /// <summary>
        /// List of base-types which all your plugins extend.
        /// This is used to locate the assemblies required.
        /// </summary>
        public IEnumerable<Type> BasePluginTypes { get; set; }

        /// <summary>
        /// List of at least one instance of a CodeActivity in each of your projects that contain CodeActivities. 
        /// This is used to locate the assemblies required to find all CodeActivity.
        /// </summary>
        public IEnumerable<Type> CodeActivityInstanceTypes { get; set; }

        /// <summary>
        /// Enable early-bound proxy types.
        /// </summary>
        public bool? EnableProxyTypes { get; set; }

        /// <summary>
        /// Sets whether all workflow definitions should be included on startup. Default is true.
        /// </summary>
        public bool? IncludeAllWorkflows { get; set; }

        /// <summary>
        /// Sets whether workflows should be triggered during execution. Default is true.
        /// </summary>
        public bool? TriggerWorkflows { get; set; }

        /// <summary>
        /// Emit workflow start, node, wait/resume, completion and failure diagnostics through
        /// the configured tracing service. Default is false. Does not suppress traces from code activities.
        /// </summary>
        public bool EnableWorkflowTracing { get; set; } = false;

        /// <summary>
        /// List of request that will not throw exceptions.
        /// </summary>
        public IEnumerable<string> ExceptionFreeRequests { get; set; }

#if DATAVERSE_SERVICE_CLIENT
        /// <summary>
        /// Settings for connecting to an online Dataverse environment for live debugging.
        /// Connection and authentication settings are supplied explicitly through Env;
        /// no appsettings.json or IConfiguration is loaded. Defaults to interactive browser sign-in.
        /// </summary>
        public Env? OnlineEnvironment { get; set; }

        /// <summary>
        /// Optional factory for creating IOnlineDataService. For testing purposes.
        /// If set, this takes precedence over OnlineEnvironment.
        /// </summary>
        internal Func<IOnlineDataService> OnlineDataServiceFactory { get; set; }
#endif

        /// <summary>
        /// Overwrites the path to the directory containing metadata files. Default is '../../Metadata/'.
        /// </summary>
        public string MetadataDirectoryPath { get; set; }

        /// <summary>
        /// Flag for if Append And Append To privilege should be check on create and update. Default is true
        /// </summary>
        public bool? AppendAndAppendToPrivilegeCheck { get; set; }

        /// <summary>
        /// Optional:
        /// Refuse a Create when the owner of the new record does not hold the Read privilege on its table, as Dataverse
        /// does. The owner is the one named in the request, otherwise the creator. Read counts at any level through a
        /// role of the owner itself; for a user, Read through a team counts at organization level only, as for a team
        /// role whose member's privilege inheritance is "Team privileges only".
        /// When disabled, Read through a team counts at any level that reaches the new record.
        /// Default is false.
        /// </summary>
        public bool OwnerReadPrivilegeCheckOnCreate { get; set; }

        /// <summary>
        /// Additional Plugin Metatdata for IPlugin direct plugin registration
        /// </summary>
        public MetaPlugin[] IPluginMetadata { get; set; }

        /// <summary>
        /// <para>Optional factory for creating new instances of ITracingService.</para>
        /// <para>If not specified, uses the built-in <see cref="TracingService"/></para>
        /// </summary>
        public ITracingServiceFactory TracingServiceFactory { get; set; }

        /// <summary>
        /// List of Extensions to XrmMockup. This can be used to extend XrmMockup functionality to a certain degree.
        /// </summary>
        public List<IXrmMockupExtension> MockUpExtensions { get; set; } = new List<IXrmMockupExtension>();

        /// <summary>
        /// Optional configuration required for RetrieveCurrenctOrganizationRequest.
        /// </summary>
        public OrganizationDetail OrganizationDetail { get; set; }

        /// <summary>
        /// List of base-types with their prefix which all your custom apis extend.
        /// This is used to locate the assemblies required.
        /// </summary>
        public IEnumerable<Tuple<string, Type>> BaseCustomApiTypes { get; set; }

        /// <summary>
        /// Optional:
        /// Proxy type assemblies to load. Used for specifying specific context types.
        /// If left empty, assemblies are found relative to dll.
        /// </summary>
        public IEnumerable<Assembly> Assemblies { get; set; }

        /// <summary>
        /// Optional:
        /// Enable the evaluation of PowerFx fields.
        /// Default is true.
        /// </summary>
        public bool EnablePowerFxFields { get; set; } = true;

        /// <summary>
        /// Optional:
        /// Throw a <see cref="MockupException"/> when a Custom API is called with a request parameter that is not registered,
        /// or sets an output parameter that is not a registered response property.
        /// When disabled, such parameters are left out and a warning is logged.
        /// Default is false.
        /// </summary>
        public bool StrictCustomApiParameters { get; set; }

        /// <summary>
        /// Optional:
        /// Simulate the Dataverse setting "Record ownership across business units" (matrix data access structure).
        /// When enabled, a record keeps the owning business unit named on Create or Update instead of always lying in
        /// its owner's business unit, and business-unit and parent-child access levels are checked against the record's
        /// owning business unit rather than its owner's business unit.
        /// A user's or team's roles reach the business unit of that user or team.
        /// Naming another owning business unit on Update moves the record, which needs the Assign right.
        /// Default is false.
        /// </summary>
        public bool RecordOwnershipAcrossBusinessUnits { get; set; }

        /// <summary>
        /// Optional:
        /// Simulate the Dataverse organization setting AlwaysMoveRecordToOwnerBusinessUnit. Only used when
        /// <see cref="RecordOwnershipAcrossBusinessUnits"/> is enabled. When true, a record given to a new owner moves
        /// into that owner's business unit unless the same request names an owning business unit; when false, it stays
        /// in its owning business unit.
        /// Default is true, as in Dataverse.
        /// </summary>
        public bool AlwaysMoveRecordToOwnerBusinessUnit { get; set; } = true;

        /// <summary>
        /// Optional:
        /// Undo everything a request wrote when it fails, including the writes of its plugins, as the Dataverse
        /// transaction does. Applies to requests sent from outside the pipeline; requests made by plugins are part of
        /// the request that triggered them. Each request of an ExecuteMultiple is undone on its own. All data is copied
        /// once for every such request. CreateMultiple, UpdateMultiple, UpsertMultiple and ExecuteTransaction are always
        /// atomic; without this setting each of them makes a copy of its own, also inside another request.
        /// Default is false.
        /// </summary>
        public bool RollbackFailedRequests { get; set; }

        /// <summary>
        /// Optional:
        /// Custom APIs implemented by plain <see cref="Microsoft.Xrm.Sdk.IPlugin"/> classes that carry no registration
        /// of their own: the unique name of each Custom API (with its publisher prefix, e.g. "new_DoSomething") and the
        /// plugin type that implements it. Request parameters and response properties of these APIs are not checked.
        /// </summary>
        public IEnumerable<Tuple<string, Type>> CustomApiPlugins { get; set; }

        /// <summary>
        /// Optional:
        /// Honour the optional parameters that skip custom logic on a request: BypassBusinessLogicExecution
        /// (CustomSync, CustomAsync or both) and BypassCustomPluginExecution. Synchronous logic is plugins and
        /// real-time workflows, asynchronous logic is asynchronous plugins and background workflows. As in Dataverse,
        /// a user without the privilege prvBypassCustomBusinessLogic respectively prvBypassCustomPlugins is refused;
        /// the privileges are read from the global privileges of the roles in the metadata.
        /// BypassBusinessLogicExecutionStepIds is not supported, since steps have no ids here, and throws.
        /// When disabled, the parameters are ignored and all logic runs.
        /// Default is false.
        /// </summary>
        public bool EnableCustomLogicBypass { get; set; }

        /// <summary>
        /// Optional:
        /// Run the plugins of CreateMultiple, UpdateMultiple, UpsertMultiple, DeleteMultiple and Upsert as Dataverse does:
        /// the plugins of each record keep the call depth and the parent context of the plugin that sent the request,
        /// instead of running as if the record had been written from outside; and every step runs once, a step on the
        /// single message for each record and a step on the bulk message for the whole request. When disabled, both
        /// also run for the counterpart of the message, so a step on Create runs twice for a record of a CreateMultiple.
        /// Default is false.
        /// </summary>
        public bool DataverseBulkPipeline { get; set; }

        /// <summary>
        /// Optional file path for diagnostic logging. When set, XrmMockup writes startup
        /// information (discovered plugins, workflows, custom APIs) to this file.
        /// </summary>
        public string LogFilePath { get; set; }

        /// <summary>
        /// Minimum log level for the built-in file logger. Default is <see cref="LogLevel.Information"/>.
        /// Only applies when <see cref="LogFilePath"/> is set. Ignored when <see cref="LoggerFactory"/> is provided,
        /// as the custom factory controls its own filtering.
        /// </summary>
        public LogLevel MinLogLevel { get; set; } = LogLevel.Information;

        /// <summary>
        /// Optional logger factory for diagnostic logging. When set, takes precedence
        /// over <see cref="LogFilePath"/>. Use this to integrate with your own logging infrastructure.
        /// </summary>
        public ILoggerFactory LoggerFactory { get; set; }
    }

#if DATAVERSE_SERVICE_CLIENT
    /// <summary>
    /// Explicit settings for connecting to an online Dataverse environment (.NET 10 only).
    /// No configuration files or IConfiguration are loaded. Unset options retain
    /// DataverseConnection's defaults, including interactive browser authentication.
    /// </summary>
    public struct Env
    {
        /// <summary>
        /// Required URL of the Dataverse environment (e.g., https://org.crm.dynamics.com).
        /// </summary>
        public string Url;

        /// <summary>
        /// Optional target Microsoft Entra tenant for browser, device-code, or Azure CLI authentication.
        /// Overrides the tenant in credential-specific options; ignored for a custom TokenCredential or broker.
        /// </summary>
        public string TenantId;

        /// <summary>
        /// Optional credential selection. When unset, defaults to InteractiveBrowserCredential.
        /// Ignored when TokenCredential is provided.
        /// </summary>
        public DataverseCredentialType? CredentialType;

        /// <summary>
        /// Optional custom Azure credential, such as DefaultAzureCredential or ClientSecretCredential.
        /// Takes precedence over CredentialType, TenantId, and credential-specific options.
        /// Configure the tenant on the supplied credential itself.
        /// </summary>
        public TokenCredential TokenCredential;

        /// <summary>
        /// Optional Azure CLI credential options, used when CredentialType is AzureCliCredential.
        /// </summary>
        public AzureCliCredentialOptions AzureCliCredentialOptions;

        /// <summary>
        /// Optional device-code credential options, used when CredentialType is DeviceCodeCredential.
        /// </summary>
        public DeviceCodeCredentialOptions DeviceCodeCredentialOptions;

        /// <summary>
        /// Optional browser credential options, used with the default or InteractiveBrowserCredential selection.
        /// </summary>
        public InteractiveBrowserCredentialOptions InteractiveBrowserCredentialOptions;

        /// <summary>
        /// Absolute Unix-domain socket path, required when CredentialType is Broker.
        /// </summary>
        public string TokenBrokerSocket;

        /// <summary>
        /// Optional broker transport timeout and response-size limits, used when CredentialType is Broker.
        /// </summary>
        public BrokerTokenCredentialOptions BrokerTokenCredentialOptions;
    }
#endif
}
