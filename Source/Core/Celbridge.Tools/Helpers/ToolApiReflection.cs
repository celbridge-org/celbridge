using System.Reflection;
using ModelContextProtocol.Server;

namespace Celbridge.Tools;

/// <summary>
/// Finds the MCP tool methods in an assembly by reflection. The caller
/// passes a formatter, which writes each language's type names and
/// parameter signatures.
/// </summary>
internal static class ToolApiReflection
{
    /// <summary>
    /// Discovers every MCP tool method in the assembly. A method is considered a
    /// tool when it carries both an McpServerTool and a ToolAlias attribute.
    /// The parameter signature is built by the caller-supplied formatter so that
    /// each language can apply its own type mapping and naming conventions.
    /// </summary>
    public static List<ToolMethodInfo> FindToolMethods(
        Assembly assembly,
        Func<MethodInfo, string> buildParameterSignature)
    {
        var results = new List<ToolMethodInfo>();

        foreach (var type in assembly.GetTypes())
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var toolAttribute = method.GetCustomAttribute<McpServerToolAttribute>();
                var aliasAttribute = method.GetCustomAttribute<ToolAliasAttribute>();

                if (toolAttribute is null || aliasAttribute is null)
                {
                    continue;
                }

                var alias = aliasAttribute.Alias;
                var dotIndex = alias.IndexOf('.');
                var namespaceName = dotIndex >= 0 ? alias[..dotIndex] : alias;
                var methodName = dotIndex >= 0 ? alias[(dotIndex + 1)..] : alias;

                var parameterSignature = buildParameterSignature(method);

                var relatedGuidesAttribute = method.GetCustomAttribute<RelatedGuidesAttribute>();
                var relatedGuides = relatedGuidesAttribute?.Names ?? (IReadOnlyList<string>)Array.Empty<string>();

                results.Add(new ToolMethodInfo(
                    namespaceName,
                    methodName,
                    parameterSignature,
                    relatedGuidesAttribute is not null,
                    relatedGuides));
            }
        }

        return results;
    }
}

/// <summary>
/// Reflected metadata for a single MCP tool method, consumed by the
/// language-specific API reference renderers.
/// </summary>
internal record class ToolMethodInfo(
    string Namespace,
    string MethodName,
    string ParameterSignature,
    bool HasRelatedGuidesAttribute,
    IReadOnlyList<string> RelatedGuides);
