using CommunityToolkit.Mvvm.ComponentModel;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// The descriptive fields of one feature flag.
/// </summary>
public sealed record FeatureFlagItemInfo
{
    /// <summary>
    /// The feature flag key written to the project's features table.
    /// </summary>
    public string FlagName { get; init; } = string.Empty;

    /// <summary>
    /// Localized title of the flag.
    /// </summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Localized description of what the flag does.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// True when the project's features table sets the flag to true.
    /// </summary>
    public bool Enabled { get; init; }
}

/// <summary>
/// One feature flag in the Features section, with a checkbox. The checkbox reports each new value to the
/// section, and the section writes the project file.
/// </summary>
public partial class FeatureFlagItemViewModel : ObservableObject
{
    private readonly FeatureFlagItemInfo _info;
    private readonly Action<string, bool> _setFlagEnabled;

    private bool _recordsChanges;

    [ObservableProperty]
    private bool _enabled;

    public FeatureFlagItemViewModel(FeatureFlagItemInfo info, Action<string, bool> setFlagEnabled)
    {
        _info = info;
        _setFlagEnabled = setFlagEnabled;

        Enabled = info.Enabled;
        _recordsChanges = true;
    }

    public string Title => _info.Title;

    public string Description => _info.Description;

    public string AutomationId => $"project-settings-feature:{_info.FlagName}";

    partial void OnEnabledChanged(bool value)
    {
        if (!_recordsChanges)
        {
            return;
        }

        _setFlagEnabled(_info.FlagName, value);
    }
}
