using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Knowledge;
using ProductHub.Domain.Knowledge;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Api.Services;

public sealed class DocumentIngestionWorker(
    IServiceScopeFactory scopes,
    ILogger<DocumentIngestionWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (await RunNextAsync(stop))
                    continue;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Document worker iteration failed.");
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<bool> RunNextAsync(CancellationToken stop)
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
            return false;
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
            return true;
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var monitorStop = new CancellationTokenSource();
        var monitor = RenewAsync(id.Value, lease, run, monitorStop.Token);
        var succeeded = false;
        try
        {
            var content = await db
                .DocumentIngestionJobs.Where(j => j.DocumentId == id)
                .Select(j => j.Content)
                .SingleAsync(run.Token);
            if (content is null)
                throw new InvalidOperationException(
                    "The uploaded document content is unavailable."
                );
            await scope
                .ServiceProvider.GetRequiredService<IVectorStore>()
                .DeleteDocumentAsync(id.Value, run.Token);
            await scope
                .ServiceProvider.GetRequiredService<DocumentIngestionService>()
                .ProcessAsync(id.Value, content, run.Token);
            succeeded = true;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Document processing {DocumentId} did not complete.", id);
        }
        finally
        {
            monitorStop.Cancel();
            await monitor;
        }
        using var finishScope = scopes.CreateScope();
        var finish = finishScope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        await finish
            .DocumentIngestionJobs.Where(j =>
                j.DocumentId == id && j.LeaseToken == lease && j.Status == "Running"
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(j => j.Status, succeeded ? "Succeeded" : "Failed")
                        .SetProperty(j => j.Content, j => succeeded ? null : j.Content)
                        .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null),
                CancellationToken.None
            );
        return true;
    }

    private async Task RenewAsync(
        Guid id,
        Guid lease,
        CancellationTokenSource run,
        CancellationToken stop
    )
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
                var expires = DateTimeOffset.UtcNow.AddMinutes(2);
                var changed = await db
                    .DocumentIngestionJobs.Where(j =>
                        j.DocumentId == id && j.LeaseToken == lease && j.Status == "Running"
                    )
                    .ExecuteUpdateAsync(s => s.SetProperty(j => j.LeaseExpiresAt, expires), stop);
                if (changed == 0)
                {
                    run.Cancel();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch
        {
            run.Cancel();
        }
    }
}
