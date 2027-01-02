using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Provisioning.Model;
using PnP.Core.Provisioning.Providers;
using PnP.Core.Provisioning.Providers.Xml;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PnP.Core.Provisioning.Test.Offline.Providers
{
    [TestClass]
    public class ObjectSecuritySchemaTests
    {
        public static IEnumerable<object[]> SchemaVersions()
        {
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2019_03 };
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2019_09 };
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2020_02 };
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2021_03 };
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2022_09 };
            yield return new object[] { XMLConstants.PROVISIONING_SCHEMA_NAMESPACE_2026_09 };
        }

        [TestMethod]
        [TestCategory("Offline")]
        [DynamicData(nameof(SchemaVersions), DynamicDataSourceType.Method)]
        public void Deserialize_ListWithoutSecurityElementHasNoSecurity(string namespaceUri)
        {
            ListInstance list = LoadList(namespaceUri, listContent: string.Empty);

            Assert.IsNull(list.Security, "A list without a Security element must not get security settings.");
        }

        [TestMethod]
        [TestCategory("Offline")]
        [DynamicData(nameof(SchemaVersions), DynamicDataSourceType.Method)]
        public void Deserialize_ListWithEmptyBreakRoleInheritanceKeepsSecurity(string namespaceUri)
        {
            ListInstance list = LoadList(namespaceUri,
                listContent: @"<pnp:Security><pnp:BreakRoleInheritance CopyRoleAssignments=""false"" ClearSubscopes=""false"" /></pnp:Security>");

            Assert.IsNotNull(list.Security, "An explicit Security element must be kept, even without role assignments.");
            Assert.IsFalse(list.Security.CopyRoleAssignments);
            Assert.IsFalse(list.Security.ClearSubscopes);
            Assert.AreEqual(0, list.Security.RoleAssignments.Count);
        }

        [TestMethod]
        [TestCategory("Offline")]
        [DynamicData(nameof(SchemaVersions), DynamicDataSourceType.Method)]
        public void Deserialize_ListWithRoleAssignmentsKeepsThem(string namespaceUri)
        {
            ListInstance list = LoadList(namespaceUri,
                listContent: @"<pnp:Security>
                  <pnp:BreakRoleInheritance CopyRoleAssignments=""true"" ClearSubscopes=""true"">
                    <pnp:RoleAssignment Principal=""Members"" RoleDefinition=""Edit"" />
                  </pnp:BreakRoleInheritance>
                </pnp:Security>");

            Assert.IsNotNull(list.Security);
            Assert.IsTrue(list.Security.CopyRoleAssignments);
            Assert.IsTrue(list.Security.ClearSubscopes);
            Assert.AreEqual("Members", list.Security.RoleAssignments.Single().Principal);
            Assert.AreEqual("Edit", list.Security.RoleAssignments.Single().RoleDefinition);
        }

        [TestMethod]
        [TestCategory("Offline")]
        [DynamicData(nameof(SchemaVersions), DynamicDataSourceType.Method)]
        public void Deserialize_DataRowAndFolderWithoutSecurityElementKeepAnEmptySecurity(string namespaceUri)
        {
            ListInstance list = LoadList(namespaceUri,
                listContent: @"<pnp:DataRows>
                  <pnp:DataRow>
                    <pnp:DataValue FieldName=""Title"">Row 1</pnp:DataValue>
                  </pnp:DataRow>
                </pnp:DataRows>
                <pnp:Folders>
                  <pnp:Folder Name=""Folder 1"" />
                </pnp:Folders>");

            Assert.IsNull(list.Security, "A list without a Security element must not get security settings.");

            DataRow row = list.DataRows.Single();
            Assert.IsNotNull(row.Security, "A data row keeps its security object, so it can still be given security.");
            Assert.AreEqual(0, row.Security.RoleAssignments.Count);

            Folder folder = list.Folders.Single();
            Assert.IsNotNull(folder.Security, "A folder keeps its security object, so it can still be given security.");
            Assert.AreEqual(0, folder.Security.RoleAssignments.Count);
        }

        private static ListInstance LoadList(string namespaceUri, string listContent)
        {
            string xml = $@"<pnp:Provisioning xmlns:pnp=""{namespaceUri}"">
  <pnp:Preferences Generator=""PnP.Core.Provisioning.Test"" />
  <pnp:Templates ID=""CONTAINER-TEMPLATE"">
    <pnp:ProvisioningTemplate ID=""SecurityTemplate"" Version=""1"">
      <pnp:Lists>
        <pnp:ListInstance Title=""Documents"" TemplateType=""101"" Url=""Shared Documents"">
          {listContent}
        </pnp:ListInstance>
      </pnp:Lists>
    </pnp:ProvisioningTemplate>
  </pnp:Templates>
</pnp:Provisioning>";

            ITemplateFormatter formatter = XMLPnPSchemaFormatter.GetSpecificFormatter(namespaceUri);

            using (Stream input = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            {
                ValidationResult validation = ((ITemplateFormatterWithValidation)formatter).GetValidationResults(input);
                string failures = validation.Exceptions == null
                    ? string.Empty
                    : string.Join(Environment.NewLine, validation.Exceptions.Select(e => e.Message));
                Assert.IsTrue(validation.IsValid, $"The test template does not validate against its schema:{Environment.NewLine}{failures}");
            }

            using (Stream input = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            {
                return formatter.ToProvisioningTemplate(input).Lists.Single();
            }
        }
    }
}
