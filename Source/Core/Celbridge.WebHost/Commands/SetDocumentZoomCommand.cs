using Celbridge.Commands;

namespace Celbridge.WebHost.Commands;

public class SetDocumentZoomCommand : CommandBase, ISetDocumentZoomCommand
{
    private readonly IDocumentZoomService _documentZoomService;

    public DocumentZoomChange Change { get; set; }

    public SetDocumentZoomCommand(IDocumentZoomService documentZoomService)
    {
        _documentZoomService = documentZoomService;
    }

    public override async Task<Result> ExecuteAsync()
    {
        await Task.CompletedTask;

        _documentZoomService.Apply(Change);

        return Result.Ok();
    }
}
