using Microsoft.Extensions.Logging;

namespace ProductHub.Application.Knowledge;

public interface IDocumentIngestionLeases
{
    Task<ClaimedDocument?> ClaimAsync(CancellationToken ct);
    Task<bool> RenewAsync(Guid id, Guid lease, CancellationToken ct);
    Task CompleteAsync(Guid id, Guid lease, bool succeeded, CancellationToken ct);
}

public sealed record ClaimedDocument(Guid DocumentId, Guid Token, byte[]? Content);

public sealed class DocumentIngestionRunner(
    IDocumentIngestionLeases leases, DocumentIngestionService ingestion, ILogger<DocumentIngestionRunner> logger)
{
    public async Task<bool> RunNextAsync(CancellationToken stop)
    {
        var job = await leases.ClaimAsync(stop);
        if (job is null)
            return false;
        var id = job.DocumentId;
        var lease = job.Token;
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var monitorStop = new CancellationTokenSource();
        var monitor = RenewAsync(id, lease, run, monitorStop.Token);
        var succeeded = false;
        try
        {
            if (job.Content is null)
                throw new InvalidOperationException("The uploaded document content is unavailable.");
            await ingestion.ProcessAsync(id, job.Content, run.Token, lease);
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
        await leases.CompleteAsync(id, lease, succeeded, CancellationToken.None);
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
                var changed = await leases.RenewAsync(id, lease, stop);
                if (!changed)
                {
                    run.Cancel();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not renew the document lease for {DocumentId}.", id);
            run.Cancel();
        }
    }
}
