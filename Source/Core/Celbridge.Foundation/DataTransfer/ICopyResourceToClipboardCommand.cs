using Celbridge.Commands;

namespace Celbridge.DataTransfer;

/// <summary>
/// Copies or cuts one or more resources to the clipboard. A cut first checks that all of the resources can be moved. If
/// the check fails, the command shows an alert and the clipboard keeps its content.
/// </summary>
public interface ICopyResourceToClipboardCommand : IExecutableCommand
{
    /// <summary>
    /// Resources to copy to the clipboard.
    /// </summary>
    List<ResourceKey> SourceResources { get; set; }

    /// <summary>
    /// Specifies if the resources are copied or cut to the clipboard.
    /// </summary>
    DataTransferMode TransferMode { get; set; }
}
