using DG.Tools.XrmMockup;
using System;

namespace DG.XrmMockupTest
{
    /// <summary>
    /// The shared fixture settings with some options changed. The metadata cache is keyed by settings instance, so
    /// a test class keeps its variant in a static field.
    /// </summary>
    internal static class SettingsVariant
    {
        public static XrmMockupSettings Of(XrmMockupSettings shared, Action<XrmMockupSettings> change)
        {
            var settings = new XrmMockupSettings
            {
                BasePluginTypes = shared.BasePluginTypes,
                BaseCustomApiTypes = shared.BaseCustomApiTypes,
                CodeActivityInstanceTypes = shared.CodeActivityInstanceTypes,
                EnableProxyTypes = shared.EnableProxyTypes,
                IncludeAllWorkflows = shared.IncludeAllWorkflows,
                ExceptionFreeRequests = shared.ExceptionFreeRequests,
                MetadataDirectoryPath = shared.MetadataDirectoryPath,
                IPluginMetadata = shared.IPluginMetadata,
            };
            change(settings);
            return settings;
        }
    }
}
