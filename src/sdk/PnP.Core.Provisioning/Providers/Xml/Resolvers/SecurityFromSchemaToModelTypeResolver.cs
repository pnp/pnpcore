using PnP.Core.Provisioning.Utilities;
using PnP.Core.Provisioning.Model;
using System;
using System.Collections.Generic;

namespace PnP.Core.Provisioning.Providers.Xml.Resolvers
{
    /// <summary>
    /// Resolver for Security settings from schema to model
    /// </summary>
    internal class SecurityFromSchemaToModelTypeResolver : ITypeResolver
    {
        public string Name => this.GetType().Name;
        public bool CustomCollectionResolver => false;

        private readonly bool _nullWhenMissing;

        public SecurityFromSchemaToModelTypeResolver(bool nullWhenMissing = false)
        {
            this._nullWhenMissing = nullWhenMissing;
        }

        public object Resolve(object source, Dictionary<string, IResolver> resolvers = null, bool recursive = false)
        {
            var security = source.GetPublicInstancePropertyValue("Security");

            if (null == security && this._nullWhenMissing)
            {
                return (null);
            }

            var result = new ObjectSecurity();

            if (null != security)
            {
                var breakRoleInheritance = security.GetPublicInstancePropertyValue("BreakRoleInheritance");

                if (null != breakRoleInheritance)
                {
                    var copyRoleAssignments = breakRoleInheritance.GetPublicInstancePropertyValue("CopyRoleAssignments");
                    if (null != copyRoleAssignments)
                    {
                        result.CopyRoleAssignments = (Boolean)copyRoleAssignments;
                    }

                    var clearSubscopes = breakRoleInheritance.GetPublicInstancePropertyValue("ClearSubscopes");
                    if (null != clearSubscopes)
                    {
                        result.ClearSubscopes = (Boolean)clearSubscopes;
                    }

                    var roleAssignments = breakRoleInheritance.GetPublicInstancePropertyValue("RoleAssignment");
                    result.RoleAssignments.AddRange(
                        PnPObjectsMapper.MapObjects<ListInstance>(roleAssignments,
                                new CollectionFromSchemaToModelTypeResolver(typeof(RoleAssignment)),
                                null,
                                recursive: true)
                                as IEnumerable<RoleAssignment>);
                }
            }

            return (result);
        }
    }
}
