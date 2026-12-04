using Celbridge.Server.Services;
using Microsoft.Extensions.Configuration;

namespace Celbridge.Tests.Server;

[TestFixture]
public class ServerServiceTests
{
    [Test]
    public void BuilderWatchesNoSettingsFile()
    {
        var builder = ServerService.CreateBuilder();

        var configuration = (IConfigurationRoot)builder.Configuration;
        var settingsFiles = configuration.Providers
            .OfType<FileConfigurationProvider>()
            .Select(provider => provider.Source)
            .ToList();

        settingsFiles.Should().OnlyContain(source => !source.ReloadOnChange);
    }

    [Test]
    public void BuilderContentRootIsTheApplicationFolder()
    {
        var workingFolder = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(Path.GetTempPath());
        try
        {
            var builder = ServerService.CreateBuilder();

            Path.TrimEndingDirectorySeparator(builder.Environment.ContentRootPath)
                .Should().Be(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        }
        finally
        {
            Directory.SetCurrentDirectory(workingFolder);
        }
    }
}
