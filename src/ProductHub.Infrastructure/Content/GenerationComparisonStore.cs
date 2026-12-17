using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;
using ProductHub.Domain.Knowledge;
using ProductHub.Domain.Products;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Content;

internal sealed class GenerationComparisonStore(ProductHubDbContext db) : IGenerationComparisonStore
{
    public Task<Guid[]> FindJobsAsync(Guid productId, string prefix, CancellationToken ct) =>
        db.GenerationJobs.AsNoTracking()
            .Where(j => j.ProductId == productId && j.IdempotencyKey.StartsWith(prefix))
            .OrderBy(j => j.IdempotencyKey).Select(j => j.Id).ToArrayAsync(ct);

    public Task<Product?> ReadProductAsync(Guid productId, CancellationToken ct) =>
        db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId, ct);

    public async Task<Guid[]> SaveAsync(
        Product product, string documentRevision, string prefix, IReadOnlyList<GenerationJob> jobs,
        CancellationToken ct)
    {
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var version = await db.Products.Where(p => p.Id == product.Id)
                    .Select(p => p.RowVersion).SingleOrDefaultAsync(ct);
                if (version is null || !version.AsSpan().SequenceEqual(product.RowVersion)
                    || await ReadDocumentRevisionAsync(product.Id, ct) != documentRevision)
                    throw new ConflictException(
                        "Product facts or sources changed while preparing the comparison. Retry with updated inputs.");
                db.GenerationJobs.AddRange(jobs);
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                await tx.CommitAsync(ct);
                db.ChangeTracker.AcceptAllChanges();
                return jobs.Select(j => j.Id).ToArray();
            });
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            var existing = await FindJobsAsync(product.Id, prefix, ct);
            if (existing.Length == 0)
                throw;
            return existing;
        }
    }

    public async Task<ComparisonJob[]> ListAsync(Guid productId, CancellationToken ct)
    {
        var jobs = await db
            .GenerationJobs.AsNoTracking()
            .Where(j => j.ProductId == productId && j.IdempotencyKey.StartsWith("experiment:"))
            .OrderByDescending(j => j.CreatedAt)
            .Take(100)
            .ToArrayAsync(ct);
        var generationKeys = jobs.Select(j => j.IdempotencyKey).ToArray();
        var generations = await db
            .AiGenerations.AsNoTracking()
            .Where(g => g.ProductId == productId && generationKeys.Contains(g.IdempotencyKey))
            .ToDictionaryAsync(g => g.IdempotencyKey, ct);
        return jobs.Select(job =>
        {
            var command = JsonSerializer.Deserialize<GenerateDraftCommand>(job.CommandJson)!;
            generations.TryGetValue(job.IdempotencyKey, out var generation);
            return new ComparisonJob(
                command.ExperimentId, job.Id, job.Status, job.Stage, job.DraftId, job.ErrorMessage,
                command.Model, command.RetrievalMode, command.Language, job.CreatedAt,
                generation is null ? null : GenerationMetadataMapper.Map(generation));
        }).ToArray();
    }

    public async Task<string> ReadDocumentRevisionAsync(Guid productId, CancellationToken ct)
    {
        var documents = await db
            .KnowledgeDocuments.AsNoTracking()
            .Where(d => d.ProductId == productId && d.Status == DocumentIngestionStatus.Completed)
            .OrderBy(d => d.Id)
            .Select(d => new
            {
                d.Id,
                d.Sha256,
                d.ExtractionVersion,
                d.SupersededByDocumentId,
            })
            .ToArrayAsync(ct);
        return JsonSerializer.Serialize(documents);
    }
}
