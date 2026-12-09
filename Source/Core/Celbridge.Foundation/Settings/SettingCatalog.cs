using Celbridge.Workspace;

namespace Celbridge.Settings;

/// <summary>
/// The catalog of every setting in the application, declared once and grouped by
/// domain. The source of truth for what settings exist. Each descriptor carries
/// the setting's key, scope, and default.
/// </summary>
public static class SettingCatalog
{
    /// <summary>
    /// Application-wide options surfaced in the settings dialog.
    /// </summary>
    public static class Application
    {
        public static readonly SettingDescriptor<ApplicationColorTheme> Theme =
            new("Application.Theme", SettingScope.Application, ApplicationColorTheme.System);

        // Empty follows the operating system's language, which is what an installation has until someone
        // chooses otherwise.
        public static readonly SettingDescriptor<string> Language =
            new("Application.Language", SettingScope.Application, string.Empty);

        // The settings dialog category the user last viewed, as a stable section key. An empty or
        // unrecognized key opens the first category.
        public static readonly SettingDescriptor<string> SettingsDialogSelectedSection =
            new("Application.SettingsDialogSelectedSection", SettingScope.Application, string.Empty);

        // The browser developer tools in editors and browser documents, and the webview_* tools that read and drive
        // their pages. No project file can change an application setting, so only the user enables Developer Tools.
        public static readonly SettingDescriptor<bool> DeveloperTools =
            new("Application.DeveloperTools", SettingScope.Application, false);

        // The zoom level of every document shown in a web view, as a percentage.
        public static readonly SettingDescriptor<int> DocumentZoom =
            new("Application.DocumentZoom", SettingScope.Application, 100);
    }

    /// <summary>
    /// Saved window geometry for non-maximized windowed mode.
    /// </summary>
    public static class Window
    {
        public static readonly SettingDescriptor<bool> UsePreferredGeometry =
            new("Window.UsePreferredGeometry", SettingScope.Application, false);

        public static readonly SettingDescriptor<bool> IsMaximized =
            new("Window.IsMaximized", SettingScope.Application, false);

        public static readonly SettingDescriptor<int> PreferredX =
            new("Window.PreferredX", SettingScope.Application, 0);

        public static readonly SettingDescriptor<int> PreferredY =
            new("Window.PreferredY", SettingScope.Application, 0);

        public static readonly SettingDescriptor<int> PreferredWidth =
            new("Window.PreferredWidth", SettingScope.Application, 0);

        public static readonly SettingDescriptor<int> PreferredHeight =
            new("Window.PreferredHeight", SettingScope.Application, 0);
    }

    /// <summary>
    /// Workspace area layout state.
    /// </summary>
    public static class Layout
    {
        // The areas the user prefers to see, as a comma separated list of area tokens. This is the layout
        // Focus and Presentation restore on the way out, not what is on screen while one of them is hiding
        // everything. No stored value means the project has no saved choice, and the workspace then shows
        // the Utility Panel and Main, plus each document area holding a tab when the project loads.
        public static readonly SettingDescriptor<string> PreferredVisibleAreas =
            new("Layout.PreferredVisibleAreas", SettingScope.Workspace, "");

        public static readonly SettingDescriptor<float> UtilityPanelWidth =
            new("Layout.UtilityPanelWidth", SettingScope.Workspace, WorkspaceConstants.UtilityPanelWidth);

        public static readonly SettingDescriptor<float> SideAreaWidth =
            new("Layout.SideAreaWidth", SettingScope.Workspace, WorkspaceConstants.SideAreaWidth);

        public static readonly SettingDescriptor<float> BottomAreaHeight =
            new("Layout.BottomAreaHeight", SettingScope.Workspace, WorkspaceConstants.BottomAreaHeight);

        public static readonly SettingDescriptor<BottomAreaAlignment> BottomAreaAlignment =
            new("Layout.BottomAreaAlignment", SettingScope.Workspace, WorkspaceConstants.BottomAreaAlignment);

        // The utility id of the active rail item (e.g. "celbridge.explorer" or a custom id). Restored on
        // load, falling back to Explorer when the persisted id no longer resolves to a rail item.
        public static readonly SettingDescriptor<string> UtilityPanelSelectedUtility =
            new("Layout.UtilityPanelSelectedUtility", SettingScope.Workspace, "");

        // The Project Settings section the user last viewed, as a stable section key. Restored when the
        // Project Settings panel is rebuilt, so a reload returns to the same section.
        public static readonly SettingDescriptor<string> ProjectSettingsSelectedSection =
            new("Layout.ProjectSettingsSelectedSection", SettingScope.Workspace, "");
    }

    /// <summary>
    /// Explorer tree options.
    /// </summary>
    public static class Explorer
    {
        public static readonly SettingDescriptor<bool> ShowHiddenFiles =
            new("Explorer.ShowHiddenFiles", SettingScope.Workspace, false);
    }

    /// <summary>
    /// Search panel options.
    /// </summary>
    public static class Search
    {
        public static readonly SettingDescriptor<bool> MatchCase =
            new("Search.MatchCase", SettingScope.Workspace, false);

        public static readonly SettingDescriptor<bool> WholeWord =
            new("Search.WholeWord", SettingScope.Workspace, false);

        public static readonly SettingDescriptor<bool> ReplaceMode =
            new("Search.ReplaceMode", SettingScope.Workspace, false);

        public static readonly SettingDescriptor<bool> FiltersVisible =
            new("Search.FiltersVisible", SettingScope.Workspace, false);

        public static readonly SettingDescriptor<string> FilesToInclude =
            new("Search.FilesToInclude", SettingScope.Workspace, "");

        public static readonly SettingDescriptor<string> FilesToExclude =
            new("Search.FilesToExclude", SettingScope.Workspace, "");

        public static readonly SettingDescriptor<bool> OnlyOpenDocuments =
            new("Search.OnlyOpenDocuments", SettingScope.Workspace, false);

        public static readonly SettingDescriptor<bool> ApplySearchExclude =
            new("Search.ApplySearchExclude", SettingScope.Workspace, true);
    }

    /// <summary>
    /// Document editor preferences and history.
    /// </summary>
    public static class Editor
    {
        public static readonly SettingDescriptor<string> PreviousNewFileExtension =
            new("Editor.PreviousNewFileExtension", SettingScope.Workspace, ".py");
    }

    /// <summary>
    /// The Download File dialog's last choice: the download folder, and whether Other Location was used.
    /// </summary>
    public static class Downloads
    {
        public static readonly SettingDescriptor<string> DownloadFolder =
            new("Downloads.DownloadFolder", SettingScope.Workspace, "");

        public static readonly SettingDescriptor<bool> DownloadToOtherLocation =
            new("Downloads.DownloadToOtherLocation", SettingScope.Workspace, false);
    }

    /// <summary>
    /// Project history. These belong to the user and installation, not to any
    /// single project, so they stay Application-scoped.
    /// </summary>
    public static class Project
    {
        public static readonly SettingDescriptor<string> PreviousProject =
            new("Project.PreviousProject", SettingScope.Application, "");

        public static readonly SettingDescriptor<List<string>> RecentProjects =
            new("Project.RecentProjects", SettingScope.Application, new List<string>());

        public static readonly SettingDescriptor<string> PreviousNewProjectFolderPath =
            new("Project.PreviousNewProjectFolderPath", SettingScope.Application, "");

        public static readonly SettingDescriptor<string> PreviousNewProjectTemplateName =
            new("Project.PreviousNewProjectTemplateName", SettingScope.Application, "");
    }

    /// <summary>
    /// The key that encrypts the values in every project's secret store.
    /// </summary>
    public static class Secrets
    {
        // 32 random bytes in base64. The project secret store creates the key at its first save.
        public static readonly SettingDescriptor<string> EncryptionKey =
            new("Secrets.EncryptionKey", SettingScope.Protected, "");
    }
}
