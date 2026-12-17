using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProductHub.Application.Knowledge;
using ProductHub.Domain.Knowledge;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Knowledge;

internal sealed class DocumentIngestionLeases(IServiceScopeFactory scopes) : IDocumentIngestionLeases
{
    public async Task<ClaimedDocument?> ClaimAsync(CancellationToken stop)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var now = DateTimeOffset.UtcNow;
        var completed = db
            .KnowledgeDocuments.Where(d => d.Status == DocumentIngestionStatus.Completed)
            .Select(d => d.Id);
        await db
            .DocumentIngestionJobs.Where(j =>
                j.Status == "Running" && completed.Contains(j.DocumentId)
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, "Succeeded")
                        .SetProperty(j => j.Content, (byte[]?)null)
                        .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null),
                stop
            );
        await db
            .DocumentIngestionJobs.Where(j => j.Status == "Running" && j.LeaseExpiresAt < now)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, "Failed"), stop);
        var interrupted = db
            .DocumentIngestionJobs.Where(j => j.Status == "Failed")
            .Select(j => j.DocumentId);
        await db
            .KnowledgeDocuments.Where(d =>
                interrupted.Contains(d.Id) && d.Status == DocumentIngestionStatus.Pending
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(d => d.Status, DocumentIngestionStatus.Failed)
                        .SetProperty(d => d.ProcessingStage, "Failed")
                        .SetProperty(d => d.ErrorCode, "worker-interrupted")
                        .SetProperty(d => d.CompletedAt, now),
                stop
            );
        var id = await db
            .DocumentIngestionJobs.Where(j => j.Status == "Queued")
            .OrderBy(j => j.DocumentId)
            .Select(j => (Guid?)j.DocumentId)
            .FirstOrDefaultAsync(stop);
        if (id is null)
            return null;
        var lease = Guid.NewGuid();
        var claimed = await db
            .DocumentIngestionJobs.Where(j => j.DocumentId == id && j.Status == "Queued")
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, "Running")
                        .SetProperty(j => j.LeaseToken, lease)
                        .SetProperty(j => j.LeaseExpiresAt, now.AddMinutes(2)),
                stop
            );
        if (claimed == 0)
            return null;

        var content = await db
            .DocumentIngestionJobs.Where(j => j.DocumentId == id && j.LeaseToken == lease)
            .Select(j => j.Content)
            .SingleOrDefaultAsync(stop);
        return new(id.Value, lease, content);
    }

    public async Task CompleteAsync(Guid id, Guid lease, bool succeeded, CancellationToken ct)
    {
        using var finishScope = scopes.CreateScope();
        var db = finishScope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var completed = db.KnowledgeDocuments
            .Where(d => d.Status == DocumentIngestionStatus.Completed)
            .Select(d => d.Id);
        await db
            .DocumentIngestionJobs.Where(j =>
                j.DocumentId == id && j.LeaseToken == lease && j.Status == "Running"
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, j => succeeded || completed.Contains(j.DocumentId) ? "Succeeded" : "Failed")
                        .SetProperty(j => j.Content, j => succeeded || completed.Contains(j.DocumentId) ? null : j.Content)
                        .SetProperty(j => j.LeaseToken, (Guid?)null)
                        .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null),
                ct
            );
    }

    public async Task<bool> RenewAsync(Guid id, Guid lease, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);
        var changed = await db
            .DocumentIngestionJobs.Where(j =>
                j.DocumentId == id && j.LeaseToken == lease && j.Status == "Running"
                && j.LeaseExpiresAt > DateTimeOffset.UtcNow
            )
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.LeaseExpiresAt, expires), ct);
        return changed > 0;
    }
}
