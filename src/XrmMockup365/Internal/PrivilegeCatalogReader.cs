using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace DG.Tools.XrmMockup.Internal
{
    /// <summary>
    /// The privilege catalog of a metadata directory, ready for lookups. It lists every privilege of the environment,
    /// so each file is read once, on the first question.
    /// </summary>
    internal class PrivilegeCatalogReader
    {
        private static readonly ConcurrentDictionary<string, PrivilegeCatalogReader> catalogs =
            new ConcurrentDictionary<string, PrivilegeCatalogReader>();

        private readonly Dictionary<Guid, MetaPrivilege> byId;
        private readonly Dictionary<string, MetaPrivilege> byName;
        private readonly Dictionary<string, string> executePrivileges;

        private PrivilegeCatalogReader(PrivilegeCatalog catalog)
        {
            byId = catalog.Privileges.GroupBy(p => p.PrivilegeId).ToDictionary(g => g.Key, g => g.First());
            byName = catalog.Privileges.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First());
            executePrivileges = (catalog.CustomApis ?? new List<MetaCustomApi>()).GroupBy(a => a.UniqueName)
                .ToDictionary(g => g.Key, g => g.First().ExecutePrivilegeName);
        }

        internal static string PathOf(XrmMockupSettings settings) =>
            Path.GetFullPath(Path.Combine(settings.MetadataDirectoryPath ?? "../../Metadata/", "PrivilegeCatalog.xml"));

        /// <summary>The catalog, or null when the metadata was generated without one.</summary>
        internal static PrivilegeCatalogReader Find(XrmMockupSettings settings)
        {
            var path = PathOf(settings);
            if (catalogs.TryGetValue(path, out var known)) return known;
            return File.Exists(path) ? catalogs.GetOrAdd(path, Read) : null;
        }

        internal MetaPrivilege Privilege(Guid id) => byId.TryGetValue(id, out var privilege) ? privilege : null;

        internal MetaPrivilege Privilege(string name) => byName.TryGetValue(name, out var privilege) ? privilege : null;

        /// <summary>The name of the privilege needed to call a Custom API; null when it needs none or is not known.</summary>
        internal string ExecutePrivilegeOf(string customApi) =>
            executePrivileges.TryGetValue(customApi, out var name) && !string.IsNullOrEmpty(name) ? name : null;

        private static PrivilegeCatalogReader Read(string path)
        {
            using (var stream = File.OpenRead(path))
                return new PrivilegeCatalogReader((PrivilegeCatalog)new DataContractSerializer(typeof(PrivilegeCatalog)).ReadObject(stream));
        }
    }
}
