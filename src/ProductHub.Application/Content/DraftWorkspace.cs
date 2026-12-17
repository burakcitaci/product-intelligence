namespace ProductHub.Application.Content;

public interface IDraftWorkspaceReader
{
    Task<DraftWorkspaceResult?> ReadAsync(
        Guid productId, int page, int pageSize, Guid? draftId, CancellationToken ct);
}

public sealed record DraftWorkspaceResult(
    IReadOnlyList<ContentDraftDto> Items, int Page, int PageSize, int TotalCount, int TotalPages,
    IReadOnlyDictionary<Guid, AiGenerationMetadataDto> Generations);
