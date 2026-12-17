using System.Text.Json;
using ProductHub.Application.Abstractions;
using ProductHub.Domain.Content;

namespace ProductHub.Application.Content;

public sealed record DraftRevisionDto(
    int Version, DateTimeOffset SavedAt, string Origin, string? AuthorId, string Title,
    string ShortDescription, string LongDescription, IReadOnlyList<string> Highlights);

public sealed class DraftQueries(IDraftStore store)
{
    public async Task<ContentDraftDto> GetAsync(
        Guid draftId,
        CancellationToken cancellationToken
    ) =>
        (await store.GetDraftAsync(draftId, cancellationToken)) is { } draft
            ? Map(draft)
            : throw new NotFoundException($"Draft '{draftId}' was not found.");

    public async Task<IReadOnlyList<ContentDraftDto>> ListAsync(
        Guid productId,
        CancellationToken cancellationToken
    )
    {
        if (await store.GetProductAsync(productId, cancellationToken) is null)
            throw new NotFoundException($"Product '{productId}' was not found.");
        return (await store.ListDraftsAsync(productId, cancellationToken)).Select(Map).ToArray();
    }

    public async Task<IReadOnlyList<DraftRevisionDto>> GetRevisionsAsync(
        Guid id,
        CancellationToken ct
    )
    {
        var draft =
            await store.GetDraftAsync(id, ct)
            ?? throw new NotFoundException("Draft was not found.");
        return RevisionsOf(draft).Select(r => new DraftRevisionDto(
            r.Version, r.SavedAt, r.Origin, r.AuthorId, r.Title, r.ShortDescription,
            r.LongDescription, r.Highlights)).ToArray();
    }

    internal static IReadOnlyList<ContentDraftRevision> RevisionsOf(ContentDraft draft) =>
        draft.Revisions.Count > 0
            ? draft.Revisions.OrderByDescending(r => r.Version).ToArray()
            :
            [
                new(
                    draft.Version,
                    draft.CreatedAt,
                    "Legacy",
                    null,
                    draft.Title,
                    draft.ShortDescription,
                    draft.LongDescription,
                    draft.Highlights.ToArray()
                ),
            ];

    public async Task<AiGenerationMetadataDto> GetGenerationMetadataAsync(
        Guid draftId,
        CancellationToken cancellationToken
    )
    {
        var draft =
            await store.GetDraftAsync(draftId, cancellationToken)
            ?? throw new NotFoundException($"Draft '{draftId}' was not found.");
        var generation =
            await store.GetGenerationByIdAsync(draft.GenerationId, cancellationToken)
            ?? throw new NotFoundException($"Generation '{draft.GenerationId}' was not found.");
        return GenerationMetadataMapper.Map(generation);
    }

    public static ContentDraftDto Map(ContentDraft draft) =>
        new(
            draft.Id,
            draft.ProductId,
            draft.Language,
            draft.Title,
            draft.ShortDescription,
            draft.LongDescription,
            draft.Highlights.ToArray(),
            draft.Status,
            draft.IsCurrent,
            draft.CreatedAt,
            draft.GenerationId,
            draft.ClaimReviewJson is null
                ? null
                : JsonSerializer.Deserialize<ClaimReviewReport>(draft.ClaimReviewJson),
            draft.Version,
            draft.SourceDraftId
        );
}
