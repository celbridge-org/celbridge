using Celbridge.Projects.Services;

namespace Celbridge.Projects.MigrationSteps;

/// <summary>
/// Enables the consoles feature in the project file, because earlier versions enabled consoles in every project
/// that did not name the feature. A file that already names the consoles feature stays the same.
/// </summary>
public sealed class ConsolesFeatureMigrationStep : IMigrationStep
{
    private const string ConsolesFeatureName = "consoles";

    public SemanticVersion TargetVersion { get; } = new SemanticVersion(1, 10, 0);

    public async Task<Result> ApplyAsync(MigrationContext context)
    {
        return await FeatureFlagMigration.EnableFeatureAsync(context, ConsolesFeatureName);
    }
}
