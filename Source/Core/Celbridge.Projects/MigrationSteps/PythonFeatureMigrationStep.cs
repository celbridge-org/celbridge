using Celbridge.Projects.Services;

namespace Celbridge.Projects.MigrationSteps;

/// <summary>
/// Enables the python feature in the project file, because every project could run Python before the feature
/// existed. A file that already names the python feature stays the same.
/// </summary>
public sealed class PythonFeatureMigrationStep : IMigrationStep
{
    private const string PythonFeatureName = "python";

    public SemanticVersion TargetVersion { get; } = new SemanticVersion(1, 8, 0);

    public async Task<Result> ApplyAsync(MigrationContext context)
    {
        return await FeatureFlagMigration.EnableFeatureAsync(context, PythonFeatureName);
    }
}
