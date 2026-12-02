namespace Altinn.Profile.Core.ProfessionalNotificationAddresses;

/// <summary>
/// Describes how a specific user has configured professional notifications for a specific organization.
/// Used by Dashboard endpoints to show whether the user has enabled "Notifications only for selected services".
/// </summary>
/// <param name="OrganizationNumber">The organization number of the party.</param>
/// <param name="HasContactInformation">Whether the user has registered any contact information for the party.</param>
/// <param name="ResourceIncludeList">
/// The resources the user has chosen to receive notifications for, with the prefix "urn:altinn:resource:".
/// Empty if the user has not limited notifications to selected services.
/// </param>
public record UserOrganizationNotificationSettings(
    string OrganizationNumber,
    bool HasContactInformation,
    IReadOnlyList<string> ResourceIncludeList)
{
    /// <summary>
    /// Gets a value indicating whether the user has limited notifications to selected services only.
    /// </summary>
    public bool OnlyForSelectedServices => ResourceIncludeList.Count > 0;
}
