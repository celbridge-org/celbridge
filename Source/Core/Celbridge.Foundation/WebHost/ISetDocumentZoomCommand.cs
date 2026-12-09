using Celbridge.Commands;

namespace Celbridge.WebHost;

/// <summary>
/// A command that moves the document zoom level one step, or resets it.
/// </summary>
public interface ISetDocumentZoomCommand : IExecutableCommand
{
    /// <summary>
    /// The move to make.
    /// </summary>
    DocumentZoomChange Change { get; set; }
}
