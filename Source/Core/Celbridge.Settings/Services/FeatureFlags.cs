using Celbridge.Messaging;

namespace Celbridge.Settings.Services;

/// <summary>
/// Implementation of IFeatureFlags that reads each flag from the loaded project's features table.
/// </summary>
public class FeatureFlags : IFeatureFlags
{
    private readonly IMessengerService _messengerService;

    private IReadOnlyDictionary<string, bool> _projectFeatures = new Dictionary<string, bool>();

    private bool _allFeaturesOff;

    public FeatureFlags(IMessengerService messengerService)
    {
        _messengerService = messengerService;
    }

    public bool IsEnabled(FeatureFlagDescriptor flag)
    {
        if (_allFeaturesOff)
        {
            return false;
        }

        return IsEnabledForProject(flag, _projectFeatures);
    }

    public bool IsEnabledForProject(FeatureFlagDescriptor flag, IReadOnlyDictionary<string, bool> projectFeatures)
    {
        if (projectFeatures.TryGetValue(flag.Name, out var isEnabled))
        {
            return isEnabled;
        }

        return false;
    }

    public void ApplyProjectFeatures(IReadOnlyDictionary<string, bool> projectFeatures)
    {
        _projectFeatures = projectFeatures;
        _messengerService.Send(new FeatureFlagsChangedMessage());
    }

    public void TurnOffAllFeatures()
    {
        _allFeaturesOff = true;
        _messengerService.Send(new FeatureFlagsChangedMessage());
    }

    public void ClearProjectFeatures()
    {
        _projectFeatures = new Dictionary<string, bool>();
        _allFeaturesOff = false;
        _messengerService.Send(new FeatureFlagsChangedMessage());
    }
}
