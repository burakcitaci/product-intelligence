using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Abstractions;
using ProductHub.Application.Content;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;
using ProductHub.Domain.Products;

namespace ProductHub.Infrastructure.Persistence;

internal sealed class ContentGenerationStore(ProductHubDbContext dbContext)
    : IContentGenerationStore, IDraftStore
{
    public Task<Product?> GetProductAsync(Guid productId, CancellationToken cancellationToken) =>
        dbContext
            .Products.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == productId, cancellationToken);

    public Task<AiGeneration?> GetGenerationAsync(
        Guid productId,
        string idempotencyKey,
        CancellationToken cancellationToken
    ) =>
        dbContext
            .AiGenerations.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.ProductId == productId && x.IdempotencyKey == idempotencyKey,
                cancellationToken
            );

    public Task<ContentDraft?> GetDraftByGenerationAsync(
        Guid generationId,
        CancellationToken cancellationToken
    ) =>
        dbContext
            .ContentDrafts.AsNoTracking()
            .Where(x => x.GenerationId == generationId && x.SourceDraftId == null)
            .OrderBy(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<ContentDraft?> GetDraftAsync(Guid draftId, CancellationToken cancellationToken) =>
        dbContext
            .ContentDrafts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == draftId, cancellationToken);

    public Task<ContentDraft?> GetDraftForUpdateAsync(
        Guid draftId,
        CancellationToken cancellationToken
    ) => dbContext.ContentDrafts.SingleOrDefaultAsync(x => x.Id == draftId, cancellationToken);

    public Task<AiGeneration?> GetGenerationByIdAsync(
        Guid generationId,
        CancellationToken cancellationToken
    ) =>
        dbContext
            .AiGenerations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == generationId, cancellationToken);

    public async Task<IReadOnlyList<ContentDraft>> ListDraftsAsync(
        Guid productId,
        CancellationToken cancellationToken
    ) =>
        await dbContext
            .ContentDrafts.AsNoTracking()
            .Where(x => x.ProductId == productId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task AddGenerationAsync(AiGeneration generation, CancellationToken cancellationToken) =>
        dbContext.AiGenerations.AddAsync(generation, cancellationToken).AsTask();

    public Task AddDraftAsync(ContentDraft draft, CancellationToken cancellationToken) =>
        dbContext.ContentDrafts.AddAsync(draft, cancellationToken).AsTask();

    public async Task RecordFailureAsync(
        AiGeneration generation, string errorCode, CancellationToken cancellationToken
    )
    {
        var stagedDrafts = dbContext.ChangeTracker.Entries<ContentDraft>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.GenerationId == generation.Id)
            .ToArray();
        foreach (var draft in stagedDrafts)
            draft.State = EntityState.Detached;
        dbContext.Entry(generation).State = EntityState.Detached;
        generation.Fail(errorCode);
        await dbContext.AiGenerations
            .Where(x => x.Id == generation.Id && x.Status == AiGenerationStatus.InProgress)
            .ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Status, generation.Status)
                .SetProperty(x => x.CompletedAt, generation.CompletedAt)
                .SetProperty(x => x.DurationMs, generation.DurationMs)
                .SetProperty(x => x.ErrorCode, generation.ErrorCode)
                .SetProperty(x => x.RetrievalStatus, generation.RetrievalStatus)
                .SetProperty(x => x.RetrievalDurationMs, generation.RetrievalDurationMs)
                .SetProperty(x => x.RetrievalErrorCode, generation.RetrievalErrorCode),
                cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(
                "This draft changed in another session. Reload it before saving or reviewing."
            );
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (
                !dbContext
                    .ChangeTracker.Entries<AiGeneration>()
                    .Any(e => e.State == EntityState.Added)
            )
                throw new ConflictException(
                    "The published version changed in another session. Reload and retry."
                );
            throw new DuplicateIdempotencyKeyException(ex);
        }
    }

    public async Task PublishAsync(ContentDraft draft, CancellationToken cancellationToken)
    {
        var expectedVersion = dbContext.Entry(draft).Property(x => x.Version).OriginalValue;
        var publishedVersion = draft.Version + 1;
        // The retry strategy repeats database statements, without accepting tracked changes before commit.
        await dbContext
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable,
                    cancellationToken
                );
                await dbContext
                    .ContentDrafts.Where(x =>
                        x.ProductId == draft.ProductId
                        && x.Language == draft.Language
                        && x.IsCurrent
                        && x.Id != draft.Id
                    )
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(x => x.IsCurrent, false)
                                .SetProperty(x => x.Version, x => x.Version + 1),
                        cancellationToken
                    );
                var updated = await dbContext
                    .ContentDrafts.Where(x => x.Id == draft.Id && x.Version == expectedVersion)
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(x => x.IsCurrent, true)
                                .SetProperty(x => x.Status, draft.Status)
                                .SetProperty(x => x.ClaimReviewJson, draft.ClaimReviewJson)
                                .SetProperty(x => x.Version, publishedVersion),
                        cancellationToken
                    );
                if (updated != 1)
                    throw new ConflictException(
                        "This draft changed in another session. Reload before publishing."
                    );
                await transaction.CommitAsync(cancellationToken);
            });
        await dbContext.Entry(draft).ReloadAsync(cancellationToken);
    }
}
