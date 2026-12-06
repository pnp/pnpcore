using System;

namespace PnP.Core.Admin.Model.SharePoint
{
    /// <summary>
    /// Contains the available options for creating a group connected team site collection
    /// </summary>
    public class TeamSiteOptions : CommonGroupSiteOptions
    {
        /// <summary>
        /// Default constuctor for creating a <see cref="TeamSiteOptions"/> object used to define a team site collection creation
        /// </summary>
        /// <param name="alias">Alias for the group to create</param>
        /// <param name="displayName">Displayname for the group to create</param>
        public TeamSiteOptions(string alias, string displayName) : base(alias, displayName)
        {
            WebTemplate = PnPAdminConstants.TeamSiteTemplate;
        }

        /// <summary>
        /// Set the owners of the team site connected group. Specify the UPN values in a string array.
        /// </summary>
        public string[] Owners { get; set; }

        /// <summary>
        /// Set the members of the team site connected group. Specify the UPN values in a string array.
        /// Note: Only applicable when application permissions are used.
        /// </summary>
        public string[] Members { get; set; }

        /// <summary>
        /// The ID of the Site Design to apply, if any (not applicable when application permissions are used)
        /// </summary>
        public Guid? SiteDesignId { get; set; }

        /// <summary>
        /// Id of the Entra ID administrative unit to create the team site's Microsoft 365 group in, if any.
        /// Requires the AdministrativeUnit.Read.All permission next to the permissions needed to create a
        /// Microsoft 365 group. When using delegated permissions the signed in user additionally needs a
        /// Groups Administrator or User Administrator role, either tenant wide or scoped to this
        /// administrative unit.
        /// </summary>
        public Guid? AdministrativeUnitId { get; set; }

        /// <summary>
        /// If true, only group members can post conversations to the group. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? AllowOnlyMembersToPost { get; set; }

        /// <summary>
        /// If true, members can view the group calendar in Outlook but cannot make changes. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? CalendarMemberReadOnly { get; set; }

        /// <summary>
        /// If true, changes made to the group in Exchange Online are not synced back to on-premises Active Directory. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? ConnectorsDisabled { get; set; }

        /// <summary>
        /// If true, this group is hidden in Outlook experiences. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? HideGroupInOutlook { get; set; }

        /// <summary>
        /// If true, members are not subscribed to the group's calendar events in Outlook. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? SubscribeMembersToCalendarEventsDisabled { get; set; }

        /// <summary>
        /// If true, group members are subscribed to receive group conversations. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? SubscribeNewGroupMembers { get; set; }

        /// <summary>
        /// If true, welcome emails are not sent to new members. Only applies when using application permissions to create the site.
        /// </summary>
        public bool? WelcomeEmailDisabled { get; set; }
    }
}
