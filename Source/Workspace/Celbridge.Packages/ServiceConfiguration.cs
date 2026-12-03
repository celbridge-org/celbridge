namespace Celbridge.Packages;

public static class ServiceConfiguration
{
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddTransient<IPackageLocalizationService, PackageLocalizationService>();
        services.AddSingleton<IFileTypeCatalog, FileTypeCatalog>();
        services.AddTransient<PackageRegistry>();
        services.AddTransient<IPackageService, PackageService>();
        services.AddTransient<IProjectSecretStore, ProjectSecretStore>();
    }
}
