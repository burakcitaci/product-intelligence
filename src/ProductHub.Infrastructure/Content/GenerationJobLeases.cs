using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProductHub.Application.Content;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Content;

internal sealed class GenerationJobLeases(IServiceScopeFactory scopes) : IGenerationJobLeases
{
    public async Task<ClaimedGeneration?> ClaimAsync(CancellationToken stop)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var job = await db
            .GenerationJobs.AsNoTracking()
            .Where(j => j.Status == "Queued" && !j.CancellationRequested)
            .OrderBy(j => j.CreatedAt)
            .FirstOrDefaultAsync(stop);
        if (job is null)
            return null;
        var lease = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var claimed = await db
            .GenerationJobs.Where(j =>
                j.Id == job.Id && j.Status == "Queued" && !j.CancellationRequested
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, "Running")
                        .SetProperty(j => j.Stage, "Retrieving")
                        .SetProperty(j => j.LeaseToken, lease)
                        .SetProperty(j => j.LeaseExpiresAt, now.AddMinutes(2))
                        .SetProperty(j => j.UpdatedAt, now),
                stop
            );
        if (claimed == 0)
            return null;
        return new(job.Id, job.ProductId, job.CommandJson, lease);
    }

    public async Task<bool> ReportProgressAsync(Guid id, Guid token, string stage, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var updated = await db
            .GenerationJobs.Where(j =>
                j.Id == id
                && j.LeaseToken == token
                && j.Status == "Running"
                && !j.CancellationRequested
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Stage, stage)
                        .SetProperty(j => j.UpdatedAt, DateTimeOffset.UtcNow),
                ct
            );
        return updated > 0;
    }

    public async Task<bool> RenewAsync(Guid id, Guid token, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var now = DateTimeOffset.UtcNow;
        var updated = await db
            .GenerationJobs.Where(j =>
                j.Id == id
                && j.LeaseToken == token
                && j.Status == "Running"
                && !j.CancellationRequested
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.LeaseExpiresAt, now.AddMinutes(2))
                        .SetProperty(j => j.UpdatedAt, now),
                ct
            );
        return updated > 0;
    }

    public async Task<GenerationRunResult?> CompleteAsync(Guid id, Guid token, GenerationRunResult result, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        if (result.Status != GenerationRunStatus.Succeeded)
        {
            var committedDraft = await (
                from job in db.GenerationJobs
                where job.Id == id && job.LeaseToken == token
                join generation in db.AiGenerations
                    on new { job.ProductId, job.IdempotencyKey } equals new { generation.ProductId, generation.IdempotencyKey }
                join draft in db.ContentDrafts on generation.Id equals draft.GenerationId
                where draft.SourceDraftId == null
                select (Guid?)draft.Id
            ).FirstOrDefaultAsync(ct);
            if (committedDraft.HasValue)
                result = new(GenerationRunStatus.Succeeded, committedDraft, null, null);
        }
        var status = result.Status.ToString();
        var stage = result.Status == GenerationRunStatus.Succeeded ? "Ready" : status;
        var finalized = await db
            .GenerationJobs.Where(j =>
                j.Id == id && j.LeaseToken == token && j.Status == "Running"
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, status)
                        .SetProperty(j => j.Stage, stage)
                        .SetProperty(j => j.DraftId, result.DraftId)
                        .SetProperty(j => j.ErrorCode, result.ErrorCode)
                        .SetProperty(j => j.ErrorMessage, result.ErrorMessage)
                        .SetProperty(j => j.LeaseToken, (Guid?)null)
                        .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null)
                        .SetProperty(j => j.UpdatedAt, DateTimeOffset.UtcNow),
                ct
            );
        return finalized > 0 ? result : null;
    }

    public async Task<IReadOnlyList<ExpiredGeneration>> ReadExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var expired = await db
            .GenerationJobs.AsNoTracking()
            .Where(j => j.Status == "Running" && j.LeaseExpiresAt < now)
            .Take(50)
            .ToArrayAsync(ct);
        var states = new List<ExpiredGeneration>();
        foreach (var job in expired)
        {
            var draft = await db
                .ContentDrafts.AsNoTracking()
                .Join(
                    db.AiGenerations,
                    d => d.GenerationId,
                    g => g.Id,
                    (d, g) => new { Draft = d, Generation = g }
                )
                .Where(x =>
                    x.Generation.ProductId == job.ProductId
                    && x.Generation.IdempotencyKey == job.IdempotencyKey
                )
                .Select(x => x.Draft.Id)
                .FirstOrDefaultAsync(ct);
            var hasGeneration = await db.AiGenerations.AnyAsync(
                g => g.ProductId == job.ProductId && g.IdempotencyKey == job.IdempotencyKey,
                ct
            );
            states.Add(new(job.Id, job.LeaseToken, job.CancellationRequested, draft, hasGeneration));
        }
        return states;
    }

    public async Task RecoverAsync(ExpiredGeneration expired, GenerationRunResult result, DateTimeOffset now, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var status = result.Status.ToString();
        var stage = result.Status == GenerationRunStatus.Succeeded ? "Ready" : status;
        await db
            .GenerationJobs.Where(j =>
                j.Id == expired.Id
                && j.LeaseToken == expired.Token
                && j.LeaseExpiresAt < now
                && j.Status == "Running"
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, status)
                        .SetProperty(j => j.Stage, stage)
                        .SetProperty(j => j.DraftId, result.DraftId)
                        .SetProperty(j => j.ErrorCode, result.ErrorCode)
                        .SetProperty(j => j.ErrorMessage, result.ErrorMessage)
                        .SetProperty(j => j.LeaseToken, (Guid?)null)
                        .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null)
                        .SetProperty(j => j.UpdatedAt, now),
                ct
            );
    }
}
