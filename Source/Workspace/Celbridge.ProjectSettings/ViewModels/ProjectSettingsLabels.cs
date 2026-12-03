using Celbridge.Packages;
using Celbridge.UserInterface.Helpers;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Which localized message describes a set of issues: the resource key to look up and the value
/// formatted into it. Choosing the message is separated from looking it up so the choice can be tested
/// without a localizer.
/// </summary>
internal sealed record IssueMessage(string ResourceKey, string Argument);

/// <summary>
/// Shared localized labels used by the Project Settings item view models. The labels are bound from
/// data templates, which resolve against the item view model, so exposing them here lets each small
/// view model surface them without taking a localizer dependency of its own.
/// </summary>
internal static class ProjectSettingsLabels
{
    // Each label reads the localizer from the ServiceLocator. A cached localizer would outlive a test fixture that
    // replaces the ServiceLocator's services.
    private static IStringLocalizer Localizer => ServiceLocator.AcquireService<IStringLocalizer>();

    public static string StringListPlaceholder => Localizer.GetString("ProjectSettings_StringListPlaceholder");
    public static string EditorPickerTooltip => Localizer.GetString("ProjectSettings_EditorPickerTooltip");
    public static string PackageEnabledLabel => Localizer.GetString("ProjectSettings_PackageEnabledLabel");
    public static string DocumentEnabledLabel => Localizer.GetString("ProjectSettings_ContributionEnabledLabel_Document");
    public static string UtilityEnabledLabel => Localizer.GetString("ProjectSettings_ContributionEnabledLabel_Utility");
    public static string ManifestLabel => Localizer.GetString("ProjectSettings_ManifestLabel");
    public static string OpenManifestTooltip => Localizer.GetString("ProjectSettings_OpenManifestTooltip");
    public static string RevealManifestTooltip => Localizer.GetString("ProjectSettings_RevealManifestTooltip");
    public static string FileExtensionsLabel => Localizer.GetString("ProjectSettings_FileExtensionsLabel");
    public static string FileEditorsEmpty => Localizer.GetString("ProjectSettings_FileEditorsEmpty");
    public static string ExplorerExcludeTitle => Localizer.GetString("ProjectSettings_ExplorerExcludeTitle");
    public static string ExplorerExcludeSubtitle => Localizer.GetString("ProjectSettings_ExplorerExcludeSubtitle");
    public static string SearchExcludeTitle => Localizer.GetString("ProjectSettings_SearchExcludeTitle");
    public static string SearchExcludeSubtitle => Localizer.GetString("ProjectSettings_SearchExcludeSubtitle");
    public static string PatternPlaceholder => Localizer.GetString("ProjectSettings_PatternPlaceholder");
    public static string InvalidPattern => Localizer.GetString("ProjectSettings_InvalidPattern");
    public static string PackageFoldersTitle => Localizer.GetString("ProjectSettings_PackageFoldersTitle");
    public static string PackageFoldersSubtitle => Localizer.GetString("ProjectSettings_PackageFoldersSubtitle");
    public static string DefaultPackageFolderTooltip => Localizer.GetString("ProjectSettings_DefaultPackageFolderTooltip");
    public static string AddPackageFolder => Localizer.GetString("ProjectSettings_AddPackageFolder");
    public static string PackageFolderBrowseTooltip => Localizer.GetString("ProjectSettings_PackageFolderBrowseTooltip");
    public static string PackageFolderPickerTitle => Localizer.GetString("ProjectSettings_PackageFolderPickerTitle");
    public static string RemovePackageFolderTooltip => Localizer.GetString("ProjectSettings_RemovePackageFolderTooltip");
    public static string InvalidPackageFolder => Localizer.GetString("ProjectSettings_InvalidPackageFolder");
    public static string ProjectRootPackageFolder => Localizer.GetString("ProjectSettings_ProjectRootPackageFolder");
    public static string ReservedPackageFolder => Localizer.GetString("ProjectSettings_ReservedPackageFolder");
    public static string RepeatedPackageFolder => Localizer.GetString("ProjectSettings_RepeatedPackageFolder");
    public static string ShortcutsEmpty => Localizer.GetString("ProjectSettings_ShortcutsEmpty");
    public static string SecretsEmpty => Localizer.GetString("ProjectSettings_SecretsEmpty");
    public static string SecretsUnavailable => Localizer.GetString("ProjectSettings_SecretsUnavailable");
    public static string AddShortcut => Localizer.GetString("ProjectSettings_AddShortcut");
    public static string ShortcutUntitled => Localizer.GetString("ProjectSettings_ShortcutUntitled");
    public static string ShortcutResourceLabel => Localizer.GetString("ProjectSettings_ShortcutResourceLabel");
    public static string ShortcutResourceDescription => Localizer.GetString("ProjectSettings_ShortcutResourceDescription");
    public static string ShortcutDescriptionLabel => Localizer.GetString("ProjectSettings_ShortcutDescriptionLabel");
    public static string ShortcutDescriptionDescription => Localizer.GetString("ProjectSettings_ShortcutDescriptionDescription");
    public static string ShortcutInvalidResource => Localizer.GetString("ProjectSettings_ShortcutInvalidResource");
    public static string ShortcutMissingResource => Localizer.GetString("ProjectSettings_ShortcutMissingResource");
    public static string ShortcutBrowseTooltip => Localizer.GetString("ProjectSettings_ShortcutBrowseTooltip");
    public static string ShortcutPickerTitle => Localizer.GetString("ProjectSettings_ShortcutPickerTitle");
    public static string ShortcutOpenTooltip => Localizer.GetString("ProjectSettings_ShortcutOpenTooltip");
    public static string ShortcutAreaLabel => Localizer.GetString("ProjectSettings_ShortcutAreaLabel");
    public static string ShortcutAreaDescription => Localizer.GetString("ProjectSettings_ShortcutAreaDescription");
    public static string ShortcutOpenOnLoadLabel => Localizer.GetString("ProjectSettings_ShortcutOpenOnLoadLabel");
    public static string ShortcutOpenOnLoadDescription => Localizer.GetString("ProjectSettings_ShortcutOpenOnLoadDescription");
    public static string ShortcutOpenOnLoadTooltip => Localizer.GetString("ProjectSettings_ShortcutOpenOnLoadTooltip");
    public static string ShortcutRailButtonLabel => Localizer.GetString("ProjectSettings_ShortcutRailButtonLabel");
    public static string ShortcutRailButtonDescription => Localizer.GetString("ProjectSettings_ShortcutRailButtonDescription");
    public static string ShortcutRailButtonTooltip => Localizer.GetString("ProjectSettings_ShortcutRailButtonTooltip");
    public static string ShortcutIconLabel => Localizer.GetString("IconPicker_FieldLabel");
    public static string ShortcutIconDescription => Localizer.GetString("IconPicker_FieldDescription");
    public static string DocumentTypeLabel => Localizer.GetString("ProjectSettings_ContributionType_Document");
    public static string UtilityTypeLabel => Localizer.GetString("ProjectSettings_ContributionType_Utility");

    public static string ContributionIssuesTitle => Localizer.GetString("ProjectSettings_ContributionIssuesTitle");

    public static string PackagesSectionIssue => Localizer.GetString("ProjectSettings_SectionIssue_Packages");

    /// <summary>
    /// The display name of a workspace area, as the shortcut area picker lists it.
    /// </summary>
    public static string WorkspaceAreaName(WorkspaceArea area)
    {
        return Localizer.GetString($"ProjectSettings_WorkspaceArea_{area}");
    }

    /// <summary>
    /// Names an editor that an association points at but that no longer opens the file type.
    /// </summary>
    public static string UnavailableEditor(string editorId) => Localizer.GetString("ProjectSettings_UnavailableEditorFormat", editorId);

    /// <summary>
    /// Formats a package's title for the Packages and Secrets sections, from the package's loaded strings. A
    /// package without a title gets a title made from the package's name.
    /// </summary>
    public static string PackageTitle(IPackageStrings packageStrings, PackageInfo package)
    {
        string name;
        if (string.IsNullOrWhiteSpace(package.Title))
        {
            name = PackageDisplayText.Humanize(package.Name);
        }
        else
        {
            name = packageStrings.Resolve(package.Title);
        }

        return Localizer.GetString("ProjectSettings_PackageNameFormat", name);
    }

    public static string PackageVersion(string version) => Localizer.GetString("ProjectSettings_PackageVersionFormat", version);

    /// <summary>
    /// Describes a contribution's dropped settings: the one issue named, or the count when there are
    /// several, so a contribution never renders a list of near-identical sentences.
    /// </summary>
    public static string ContributionIssues(IReadOnlyList<ContributionIssue> issues)
    {
        var message = ContributionIssueMessage(issues);

        return Localizer.GetString(message.ResourceKey, message.Argument);
    }

    /// <summary>
    /// Describes which of a package's contributions have dropped settings: the one named, or the count.
    /// </summary>
    public static string PackageIssues(IReadOnlyList<string> contributionNames)
    {
        var message = PackageIssueMessage(contributionNames);

        return Localizer.GetString(message.ResourceKey, message.Argument);
    }

    /// <summary>
    /// Chooses the message for a contribution's dropped settings. A single issue is named by the value
    /// that could not be applied; several are reported as a count, which also covers a mix of kinds.
    /// </summary>
    internal static IssueMessage ContributionIssueMessage(IReadOnlyList<ContributionIssue> issues)
    {
        if (issues.Count == 1)
        {
            var issue = issues[0];
            if (issue.Kind == ContributionIssueKind.UnresolvedIcon)
            {
                return new IssueMessage("ProjectSettings_ContributionIssue_UnresolvedIcon_Single", issue.Value);
            }

            if (issue.Kind == ContributionIssueKind.UnknownField)
            {
                return new IssueMessage("ProjectSettings_ContributionIssue_UnknownField_Single", issue.Value);
            }
        }

        return new IssueMessage("ProjectSettings_ContributionIssue_Multiple", issues.Count.ToString());
    }

    /// <summary>
    /// Chooses the message naming which of a package's contributions have dropped settings.
    /// </summary>
    internal static IssueMessage PackageIssueMessage(IReadOnlyList<string> contributionNames)
    {
        if (contributionNames.Count == 1)
        {
            return new IssueMessage("ProjectSettings_PackageIssue_Single", contributionNames[0]);
        }

        return new IssueMessage("ProjectSettings_PackageIssue_Multiple", contributionNames.Count.ToString());
    }

    public static string BuiltInPackageName(string name) => Localizer.GetString("ProjectSettings_BuiltInPackageNameFormat", name);
}
