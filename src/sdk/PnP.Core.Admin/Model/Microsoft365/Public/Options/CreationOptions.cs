using System;

namespace PnP.Core.Admin.Model.Microsoft365
{
    /// <summary>
    /// Options to control a creation flow
    /// </summary>
    public class CreationOptions
    {
        /// <summary>
        /// Number of times to check for provisioning complete status. Defaults to 10 if not set.
        /// </summary>
        public int? MaxStatusChecks { get; set; }

        /// <summary>
        /// Defines the wait time in seconds after a status check. Defaults to 1 if not set.
        /// </summary>
        public int? WaitAfterStatusCheck { get; set; }

        /// <summary>
        /// Id of the Entra ID administrative unit to create the group in. When set the group is created
        /// through the administrative unit rather than at the root of the directory, which needs no more
        /// than AdministrativeUnit.Read.All. Moving an already created group into the unit afterwards
        /// would instead need AdministrativeUnit.ReadWrite.All, which grants write access to every
        /// administrative unit in the tenant.
        /// </summary>
        public Guid? AdministrativeUnitId { get; set; }
    }
}
