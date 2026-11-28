using System.Text.RegularExpressions;

namespace Celbridge.Projects;

/// <summary>
/// Recognizes the table headers and comment lines in the text of a project file. A migration step uses this class
/// to edit the file line by line, keeping the file's comments and layout.
/// </summary>
internal static class ProjectFileLines
{
    private static readonly Regex TableHeaderRegex = new(@"^\s*\[");
    private static readonly Regex CelbridgeHeaderRegex = new(@"^\s*\[\s*celbridge\s*\]\s*(#.*)?$");
    private static readonly Regex CommentLineRegex = new(@"^\s*#");

    /// <summary>
    /// Returns true if the line starts a table or an array of tables.
    /// </summary>
    public static bool IsTableHeader(string line)
    {
        return TableHeaderRegex.IsMatch(line);
    }

    /// <summary>
    /// Returns true if the line is the [celbridge] header.
    /// </summary>
    public static bool IsCelbridgeHeader(string line)
    {
        return CelbridgeHeaderRegex.IsMatch(line);
    }

    /// <summary>
    /// Returns true if the line contains only a comment.
    /// </summary>
    public static bool IsCommentLine(string line)
    {
        return CommentLineRegex.IsMatch(line);
    }

    /// <summary>
    /// Returns the index of the first table header at or after the start index, or the line count when no header
    /// follows.
    /// </summary>
    public static int FindNextTableHeader(IReadOnlyList<string> lines, int startIndex)
    {
        for (var index = startIndex; index < lines.Count; index++)
        {
            if (IsTableHeader(lines[index]))
            {
                return index;
            }
        }

        return lines.Count;
    }
}
