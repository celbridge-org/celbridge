using System.Reflection;
using Celbridge.Settings;

namespace Celbridge.Tests.Settings;

/// <summary>
/// Checks the keys of the settings in SettingCatalog.
/// </summary>
[TestFixture]
public class SettingCatalogTests
{
    [Test]
    public void Keys_DifferBeyondLetterCase()
    {
        // A Protected setting's credential file is named after the setting's key, and Windows ignores letter case in
        // file names. So two keys that differ only in letter case would share one file.
        var keys = CatalogDescriptors()
            .Select(descriptor => descriptor.Key.ToUpperInvariant())
            .ToList();

        keys.Should().NotBeEmpty();
        keys.Should().OnlyHaveUniqueItems();
    }

    private static IEnumerable<ISettingDescriptor> CatalogDescriptors()
    {
        return typeof(SettingCatalog)
            .GetNestedTypes(BindingFlags.Public)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Select(field => field.GetValue(null))
            .OfType<ISettingDescriptor>();
    }
}
