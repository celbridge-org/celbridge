namespace Celbridge.Projects;

/// <summary>
/// Provides access to available project templates and project creation from templates.
/// </summary>
public interface IProjectTemplateService
{
    /// <summary>
    /// Returns all available project templates.
    /// </summary>
    IReadOnlyList<ProjectTemplate> GetTemplates();

    /// <summary>
    /// Returns the default template (Empty Project).
    /// </summary>
    ProjectTemplate GetDefaultTemplate();

    /// <summary>
    /// Creates a new project from a template, and creates the project folder if it doesn't exist. Adds Celbridge's
    /// .gitignore if the folder has no .gitignore. Fails without changing the folder if it already contains anything
    /// with the same name as one of the template's files.
    /// </summary>
    Task<Result> CreateFromTemplateAsync(string projectFolderPath, ProjectTemplate template);
}
