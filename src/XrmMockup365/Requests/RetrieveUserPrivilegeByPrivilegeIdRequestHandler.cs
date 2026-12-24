using DG.Tools.XrmMockup.Database;
using DG.Tools.XrmMockup.Internal;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.ServiceModel;
using HeldPrivilege = Microsoft.Crm.Sdk.Messages.RolePrivilege;

namespace DG.Tools.XrmMockup
{
    /// <summary>
    /// Answers whether a user holds a privilege, through their own roles and the roles of their teams: one entry per
    /// role that grants it. The privilege is found by its id in the privilege catalog of the metadata directory.
    /// </summary>
    internal class RetrieveUserPrivilegeByPrivilegeIdRequestHandler : RequestHandler
    {
        // The catalog lists every privilege of the environment, so it is read once per file, on the first question.
        private static readonly ConcurrentDictionary<string, Dictionary<Guid, MetaPrivilege>> catalogs =
            new ConcurrentDictionary<string, Dictionary<Guid, MetaPrivilege>>();

        internal RetrieveUserPrivilegeByPrivilegeIdRequestHandler(Core core, XrmDb db, MetadataSkeleton metadata, Security security)
            : base(core, db, metadata, security, "RetrieveUserPrivilegeByPrivilegeId") { }

        internal override OrganizationResponse Execute(OrganizationRequest orgRequest, EntityReference userRef)
        {
            var request = MakeRequest<RetrieveUserPrivilegeByPrivilegeIdRequest>(orgRequest);

            if (!db.HasRow(new EntityReference(LogicalNames.SystemUser, request.UserId)))
                throw new FaultException($"systemuser With Id = {request.UserId} Does Not Exist");
            if (!GetCatalog().TryGetValue(request.PrivilegeId, out var privilege))
                throw new FaultException($"privilege With Id = {request.PrivilegeId} Does Not Exist");

            var held = security.GetPermissionCheckRoles(request.UserId)
                .Select(role => new { Role = role, Grant = FindGrant(role, privilege) })
                .Where(x => x.Grant != null)
                .Select(x => ToHeldPrivilege(privilege, x.Grant.PrivilegeDepth, x.Role.BusinessUnitId?.Id ?? Guid.Empty))
                .ToArray();

            // The admin user passes every check, whatever the metadata says about its role.
            if (held.Length == 0 && request.UserId == core.AdminUserRef.Id)
                held = new[] { ToHeldPrivilege(privilege, PrivilegeDepth.Global, core.RootBusinessUnitRef.Id) };

            var response = new RetrieveUserPrivilegeByPrivilegeIdResponse();
            response.Results["RolePrivileges"] = held;
            return response;
        }

        private static RolePrivilege FindGrant(SecurityRole role, MetaPrivilege privilege)
        {
            RolePrivilege grant = null;
            if (privilege.Tables == null || privilege.Tables.Count == 0)
            {
                role.GlobalPrivileges?.TryGetValue(privilege.Name, out grant);
                return grant;
            }

            // A privilege on several tables, as on the activities, is granted on all of them at once.
            return privilege.Tables.Any(table => role.Privileges.TryGetValue(table, out var rights) &&
                rights.TryGetValue(privilege.AccessRight, out grant)) ? grant : null;
        }

        private static HeldPrivilege ToHeldPrivilege(MetaPrivilege privilege, PrivilegeDepth depth, Guid businessUnitId)
        {
            return new HeldPrivilege
            {
                PrivilegeId = privilege.PrivilegeId,
                PrivilegeName = privilege.Name,
                Depth = depth,
                BusinessUnitId = businessUnitId
            };
        }

        private Dictionary<Guid, MetaPrivilege> GetCatalog()
        {
            var directory = core.GetMockupSettings().MetadataDirectoryPath ?? "../../Metadata/";
            return catalogs.GetOrAdd(Path.GetFullPath(Path.Combine(directory, "PrivilegeCatalog.xml")), ReadCatalog);
        }

        private static Dictionary<Guid, MetaPrivilege> ReadCatalog(string path)
        {
            if (!File.Exists(path))
                throw new MockupException(
                    $"RetrieveUserPrivilegeByPrivilegeId looks the privilege up in the privilege catalog, but '{path}' does not exist. Generate the metadata again to get it.");

            using (var stream = File.OpenRead(path))
            {
                var catalog = (PrivilegeCatalog)new DataContractSerializer(typeof(PrivilegeCatalog)).ReadObject(stream);
                return catalog.Privileges.GroupBy(p => p.PrivilegeId).ToDictionary(g => g.Key, g => g.First());
            }
        }
    }
}
