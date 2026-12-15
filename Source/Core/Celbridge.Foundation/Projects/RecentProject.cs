namespace Celbridge.Projects;

/// <summary>
/// An entry in the recently used projects list. ProjectFilePath is the full path of the project file, and
/// ProjectFolderPath is the folder that contains the file. ProjectName is the name of that folder.
/// </summary>
public record RecentProject(
    string ProjectFilePath,
    string ProjectFolderPath,
    string ProjectName);
