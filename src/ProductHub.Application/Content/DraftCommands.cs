using System.Text.Json;
using ProductHub.Application.Abstractions;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;

namespace ProductHub.Application.Content;

public sealed class DraftCommands(IDraftStore store)
{
    public async Task<ContentDraftDto> ApproveAsync(
        Guid draftId, CancellationToken ct, bool acknowledgeWarnings = false,
        string? reviewerId = null, int? version = null, bool publish = false)
    {
        var draft = await LoadForUpdateAsync(draftId, version, ct);
        if (draft.Status != ContentDraftStatus.PendingReview)
            throw new ConflictException("Draft cannot be reviewed from its current status.");

        if (draft.ClaimReviewJson is not null
            && JsonSerializer.Deserialize<ClaimReviewReport>(draft.ClaimReviewJson) is { RequiresAcknowledgement: true } review)
        {
            if (!acknowledgeWarnings || string.IsNullOrWhiteSpace(reviewerId))
                throw new ConflictException(
                    "Inspect the claim evidence and explicitly acknowledge review warnings before approval.");
            draft.RecordClaimReview(JsonSerializer.Serialize(review with
            {
                WarningsAcknowledged = true,
                AcknowledgedBy = reviewerId,
                AcknowledgedAt = DateTimeOffset.UtcNow,
            }));
        }
        draft.Approve();
        if (publish)
            await store.PublishAsync(draft, ct);
        else
            await store.SaveChangesAsync(ct);
        return DraftQueries.Map(draft);
    }

    public async Task<ContentDraftDto> RejectAsync(Guid draftId, CancellationToken ct, int? version = null)
    {
        var draft = await LoadForUpdateAsync(draftId, version, ct);
        try
        {
            draft.Reject();
        }
        catch (InvalidOperationException)
        {
            throw new ConflictException("Draft cannot be reviewed from its current status.");
        }
        await store.SaveChangesAsync(ct);
        return DraftQueries.Map(draft);
    }

    private async Task<ContentDraft> LoadForUpdateAsync(Guid draftId, int? version, CancellationToken ct)
    {
        var draft = await store.GetDraftForUpdateAsync(draftId, ct)
            ?? throw new NotFoundException($"Draft '{draftId}' was not found.");
        CheckVersion(draft, version);
        return draft;
    }

    public async Task<ContentDraftDto> SetCurrentAsync(
        Guid draftId,
        CancellationToken cancellationToken,
        int? version = null
    )
    {
        var draft =
            await store.GetDraftForUpdateAsync(draftId, cancellationToken)
            ?? throw new NotFoundException($"Draft '{draftId}' was not found.");
        CheckVersion(draft, version);
        if (draft.Status != ContentDraftStatus.Approved)
            throw new ConflictException("Only approved drafts can be published.");
        if (draft.ClaimReviewJson is not null)
        {
            var review = JsonSerializer.Deserialize<ClaimReviewReport>(draft.ClaimReviewJson)!;
            if (review.RequiresAcknowledgement && !review.WarningsAcknowledged)
                throw new ConflictException(
                    "Review warnings must be acknowledged before publishing."
                );
        }
        if (!draft.IsCurrent)
            await store.PublishAsync(draft, cancellationToken);
        return DraftQueries.Map(draft);
    }

    public async Task<ContentDraftDto> UpdateDraftAsync(
        Guid draftId,
        UpdateDraftCommand command,
        CancellationToken cancellationToken
    )
    {
        var errors = ValidateDraftUpdate(command);
        if (errors.Count > 0)
            throw new ValidationException(errors);
        var draft =
            await store.GetDraftForUpdateAsync(draftId, cancellationToken)
            ?? throw new NotFoundException($"Draft '{draftId}' was not found.");
        CheckVersion(draft, command.Version);
        try
        {
            draft.UpdateContent(
                command.Title,
                command.ShortDescription,
                command.LongDescription,
                command.Highlights
            );
        }
        catch (InvalidOperationException)
        {
            throw new ConflictException(
                "Only pending drafts can be edited. Create an editable copy of a reviewed draft."
            );
        }
        Reassess(draft, draft.ClaimReviewJson);
        draft.RecordRevision("Edit", command.AuthorId);
        await store.SaveChangesAsync(cancellationToken);
        return DraftQueries.Map(draft);
    }

    public async Task<ContentDraftDto> CopyAsync(
        Guid id,
        int? revision,
        string? authorId,
        CancellationToken ct
    )
    {
        var source =
            await store.GetDraftAsync(id, ct)
            ?? throw new NotFoundException("Draft was not found.");
        var content = revision is null
            ? null
            : DraftQueries.RevisionsOf(source).SingleOrDefault(r => r.Version == revision)
                ?? throw new NotFoundException("Revision was not found.");
        var copy = ContentDraft.Create(
            source.ProductId,
            source.Language,
            content?.Title ?? source.Title,
            content?.ShortDescription ?? source.ShortDescription,
            content?.LongDescription ?? source.LongDescription,
            content?.Highlights ?? source.Highlights.ToArray(),
            source.GenerationId
        );
        copy.SetSourceDraft(source.Id);
        Reassess(copy, source.ClaimReviewJson);
        copy.RecordRevision(revision is null ? "Copy" : "Restore", authorId);
        await store.AddDraftAsync(copy, ct);
        await store.SaveChangesAsync(ct);
        return DraftQueries.Map(copy);
    }

    private static void CheckVersion(ContentDraft draft, int? expected)
    {
        if (expected.HasValue && expected.Value != draft.Version)
            throw new ConflictException(
                "This draft changed in another session. Reload it before saving or reviewing."
            );
    }

    private static void Reassess(ContentDraft draft, string? reviewJson)
    {
        if (reviewJson is null)
            return;
        var context = JsonSerializer.Deserialize<ClaimReviewReport>(reviewJson)!.Context;
        draft.RecordClaimReview(
            JsonSerializer.Serialize(
                ClaimReview.Assess(
                    new(
                        draft.Title,
                        draft.ShortDescription,
                        draft.LongDescription,
                        draft.Highlights
                    ),
                    context
                )
            )
        );
    }

    private static Dictionary<string, string[]> ValidateDraftUpdate(UpdateDraftCommand command)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(command.Title) || command.Title.Trim().Length > 200)
            errors["title"] = ["Title is required and must not exceed 200 characters."];
        if (
            string.IsNullOrWhiteSpace(command.ShortDescription)
            || command.ShortDescription.Trim().Length > 500
        )
            errors["shortDescription"] =
            [
                "Short description is required and must not exceed 500 characters.",
            ];
        if (
            string.IsNullOrWhiteSpace(command.LongDescription)
            || command.LongDescription.Trim().Length > 8000
        )
            errors["longDescription"] =
            [
                "Long description is required and must not exceed 8000 characters.",
            ];
        if (
            command.Highlights is null
            || command.Highlights.Count > 5
            || command.Highlights.Any(x => string.IsNullOrWhiteSpace(x) || x.Trim().Length > 300)
        )
            errors["highlights"] =
            [
                "At most five highlights are allowed; supplied highlights must be non-empty and at most 300 characters.",
            ];
        return errors;
    }
}
