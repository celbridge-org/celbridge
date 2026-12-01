using StreamJsonRpc;

namespace Celbridge.Host;

public static class ContextRpcMethods
{
    public const string GetContext = "host/getContext";

    // Host to client. Carries the page's new capability context whenever the context changes, for example when
    // the package's secrets change.
    public const string ContextChanged = "host/contextChanged";
}

public static class HostContextExtensions
{
    /// <summary>
    /// Sends the page its new capability context.
    /// </summary>
    public static Task NotifyContextChangedAsync(this CelbridgeHost host, CelbridgeContext context)
        => host.Rpc.NotifyWithParameterObjectAsync(ContextRpcMethods.ContextChanged, context);
}

/// <summary>
/// RPC service interface for retrieving the custom editor's capability context.
/// </summary>
public interface IHostContext
{
    /// <summary>
    /// Returns the editor's secrets and options.
    /// </summary>
    [JsonRpcMethod(ContextRpcMethods.GetContext)]
    CelbridgeContext GetContext();
}
