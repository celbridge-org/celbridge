using Celbridge.Settings.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Celbridge.Settings.Platform;

/// <summary>
/// Registers the Settings services whose implementation is selected per platform.
/// </summary>
public static class PlatformServiceConfiguration
{
    public static void ConfigureServices(IServiceCollection services)
    {
        // The credential store is platform-specific. macOS keeps the secret in the login Keychain. Other
        // heads encrypt it with DPAPI, and keep the ciphertext in a file for each credential.
        if (OperatingSystem.IsMacOS())
        {
            services.AddSingleton<ICredentialStore, MacOSKeychainCredentialStore>();
        }
        else
        {
            services.AddSingleton<ICredentialStore, DpapiCredentialStore>();
        }
    }
}
