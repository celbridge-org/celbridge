using System.Collections.ObjectModel;
using Celbridge.Projects;
using Celbridge.Settings;
using Microsoft.Extensions.Localization;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Drives the Features section: every known feature flag, grouped by area, with a checkbox. Edits write
/// straight through to the .celbridge file.
/// </summary>
public class FeatureFlagsSectionViewModel : ProjectSettingsSectionViewModel
{
    private readonly IStringLocalizer _stringLocalizer;

    public ObservableCollection<FeatureFlagGroupViewModel> Groups { get; } = new();

    public FeatureFlagsSectionViewModel(ProjectSettingsContext context, IStringLocalizer stringLocalizer)
        : base(context)
    {
        _stringLocalizer = stringLocalizer;
    }

    public override void Load()
    {
        Groups.Clear();

        var config = GetConfig();
        if (config is null)
        {
            return;
        }

        foreach (var groupDescriptor in FeatureFlagCatalog.Groups)
        {
            var flags = new List<FeatureFlagItemViewModel>();
            foreach (var descriptor in groupDescriptor.Flags)
            {
                var info = new FeatureFlagItemInfo
                {
                    FlagName = descriptor.Name,
                    Title = _stringLocalizer.GetString(descriptor.TitleKey),
                    Description = _stringLocalizer.GetString(descriptor.DescriptionKey),
                    Enabled = config.Features.GetValueOrDefault(descriptor.Name),
                };

                var flag = new FeatureFlagItemViewModel(info, SetFlagEnabled);
                flags.Add(flag);
            }

            Groups.Add(new FeatureFlagGroupViewModel(_stringLocalizer.GetString(groupDescriptor.TitleKey), flags));
        }
    }

    private void SetFlagEnabled(string flagName, bool enabled)
    {
        if (enabled)
        {
            EditConfig(draft => draft.SetFeatureFlag(flagName, true));
            return;
        }

        EditConfig(draft => draft.RemoveFeatureFlag(flagName));
    }
}
