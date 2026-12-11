#nullable enable

using System.Collections.Generic;

namespace Altinn.Profile.Models.Dashboard
{
    /// <summary>
    /// Response model for how a user has configured professional notifications for an organization in the Support Dashboard.
    /// </summary>
    public class DashboardUserOrganizationNotificationSettingsResponse
    {
        /// <summary>
        /// Gets or sets the organization number the settings apply to.
        /// </summary>
        public required string OrganizationNumber { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the user has registered any contact information for the organization.
        /// </summary>
        public bool HasContactInformation { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the user has enabled "Notifications only for selected services"
        /// for the organization, meaning notifications are limited to the services in <see cref="ResourceIncludeList"/>.
        /// </summary>
        public bool OnlyForSelectedServices { get; set; }

        /// <summary>
        /// Gets or sets the services the user has chosen to receive notifications for.
        /// This is a list of resource IDs with the prefix "urn:altinn:resource:".
        /// Empty if <see cref="OnlyForSelectedServices"/> is false.
        /// </summary>
        public List<string> ResourceIncludeList { get; set; } = [];
    }
}
