namespace Celbridge.Settings;

/// <summary>
/// Reports which features are on. A flag is on only when the loaded project's features table sets the flag to true.
/// </summary>
public interface IFeatureFlags
{
    /// <summary>
    /// Returns true if the loaded project turns the flag on, and the features are not all turned off.
    /// </summary>
    bool IsEnabled(FeatureFlagDescriptor flag);

    /// <summary>
    /// Returns true if the given features table turns the flag on. The loaded project's features and
    /// TurnOffAllFeatures play no part, so a project's features resolve before the workspace applies them.
    /// </summary>
    bool IsEnabledForProject(FeatureFlagDescriptor flag, IReadOnlyDictionary<string, bool> projectFeatures);

    /// <summary>
    /// Applies the loaded project's features table, keyed by flag name.
    /// </summary>
    void ApplyProjectFeatures(IReadOnlyDictionary<string, bool> projectFeatures);

    /// <summary>
    /// Turns every feature off, the project's own features included. The features stay off until the project's
    /// features are cleared.
    /// </summary>
    void TurnOffAllFeatures();

    /// <summary>
    /// Clears the loaded project's features, which leaves every feature off.
    /// </summary>
    void ClearProjectFeatures();
}
