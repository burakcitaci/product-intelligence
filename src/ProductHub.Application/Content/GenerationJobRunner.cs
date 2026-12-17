using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ProductHub.Application.Content;

public interface IGenerationJobLeases
{
    Task<ClaimedGeneration?> ClaimAsync(CancellationToken ct);
    Task<bool> ReportProgressAsync(Guid id, Guid token, string stage, CancellationToken ct);
    Task<bool> RenewAsync(Guid id, Guid token, CancellationToken ct);
    Task<GenerationRunResult?> CompleteAsync(Guid id, Guid token, GenerationRunResult result, CancellationToken ct);
    Task<IReadOnlyList<ExpiredGeneration>> ReadExpiredAsync(DateTimeOffset now, CancellationToken ct);
    Task RecoverAsync(ExpiredGeneration expired, GenerationRunResult result, DateTimeOffset now, CancellationToken ct);
}

public sealed record ClaimedGeneration(Guid Id, Guid ProductId, string CommandJson, Guid Token);
public sealed record ExpiredGeneration(Guid Id, Guid? Token, bool CancellationRequested, Guid DraftId, bool HasGeneration);
public enum GenerationRunStatus { Queued, Succeeded, Failed, Cancelled }
public sealed record GenerationRunResult(GenerationRunStatus Status, Guid? DraftId, string? ErrorCode, string? ErrorMessage);

public sealed class GenerationJobRunner(
    IGenerationJobLeases leases, ContentGenerationService generation, ILogger<GenerationJobRunner> logger)
{
    public async Task<bool> RunNextAsync(CancellationToken stop)
    {
        var job = await leases.ClaimAsync(stop);
        if (job is null)
            return false;
        var lease = job.Token;
        var elapsed = Stopwatch.StartNew();
        logger.LogInformation(
            "Started generation job {JobId} for product {ProductId}.",
            job.Id,
            job.ProductId
        );
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var monitorStop = new CancellationTokenSource();
        var monitor = MonitorAsync(job.Id, lease, run, monitorStop.Token);
        var status = GenerationRunStatus.Failed;
        string? code = null;
        string? message = null;
        Guid? draftId = null;
        try
        {
            var command = JsonSerializer.Deserialize<GenerateDraftCommand>(job.CommandJson)!;
            var result = await generation.GenerateAsync(
                    command, run.Token, async (stage, ct) =>
                    {
                        var updated = await leases.ReportProgressAsync(job.Id, lease, stage, ct);
                        if (!updated)
                        {
                            run.Cancel();
                            ct.ThrowIfCancellationRequested();
                        }
                        logger.LogInformation(
                            "Generation job {JobId} entered stage {Stage}.",
                            job.Id,
                            stage
                        );
                    }
                );
            draftId = result.Id;
            status = GenerationRunStatus.Succeeded;
        }
        catch (OperationCanceledException)
        {
            status = GenerationRunStatus.Cancelled;
            code = "cancelled";
            message = "Generation was cancelled. A fresh key is needed to retry.";
            logger.LogInformation("Generation job {JobId} was cancelled.", job.Id);
        }
        catch (GenerationUnavailableException error)
        {
            code = error.ErrorCode;
            message = error.Message;
            logger.LogWarning(
                "Generation job {JobId} could not complete with code {ErrorCode}.",
                job.Id,
                code
            );
        }
        catch (Exception error)
        {
            code = "generation-failed";
            message =
                "Generation could not complete. Inspect server logs and use a fresh key to retry.";
            logger.LogError(error, "Generation job {JobId} failed.", job.Id);
        }
        finally
        {
            monitorStop.Cancel();
            await monitor;
        }
        // A draft committed just before cancellation remains a success, and is never auto-published.
        var finalized = await leases.CompleteAsync(job.Id, lease, new(status, draftId, code, message),
            CancellationToken.None);
        if (finalized is null)
        {
            logger.LogWarning(
                "Generation job {JobId} finished as {Status}, but its lease was no longer current.",
                job.Id,
                status
            );
        }
        else
        {
            logger.LogInformation(
                "Generation job {JobId} finished as {Status} in {ElapsedMilliseconds} ms. Draft: {DraftId}; error code: {ErrorCode}.",
                job.Id,
                finalized.Status,
                elapsed.ElapsedMilliseconds,
                finalized.DraftId,
                finalized.ErrorCode
            );
        }
        return true;
    }

    private async Task MonitorAsync(
        Guid id,
        Guid lease,
        CancellationTokenSource run,
        CancellationToken stop
    )
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var updated = await leases.RenewAsync(id, lease, stop);
                if (!updated)
                {
                    run.Cancel();
                    break;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogError(error, "Generation lease heartbeat failed for {JobId}.", id);
            run.Cancel();
        }
    }

    public async Task RecoverAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var job in await leases.ReadExpiredAsync(now, ct))
        {
            var status =
                job.DraftId != Guid.Empty ? GenerationRunStatus.Succeeded
                : job.CancellationRequested ? GenerationRunStatus.Cancelled
                : job.HasGeneration ? GenerationRunStatus.Failed
                : GenerationRunStatus.Queued;
            var code = status == GenerationRunStatus.Failed ? "interrupted" : null;
            var message = code is null
                ? null
                : "Worker interrupted; model execution is uncertain. Use a fresh idempotency key to retry.";
            await leases.RecoverAsync(job, new(status,
                job.DraftId == Guid.Empty ? null : job.DraftId, code, message), now, ct);
        }
    }
}
