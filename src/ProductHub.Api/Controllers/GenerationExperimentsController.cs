using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProductHub.Application.Content;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;
using ProductHub.Domain.Knowledge;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class GenerationExperimentsController(
    ProductHubDbContext db,
    KnowledgeSearchService search,
    IOptions<AiSettings> settings
) : ControllerBase
{
    [HttpPost("api/products/{productId:guid}/experiments")]
    public async Task<IActionResult> Create(
        Guid productId,
        ExperimentRequest request,
        [FromHeader(Name = "Idempotency-Key")] Guid? key,
        CancellationToken ct
    )
    {
        if (
            key is null
            || key == Guid.Empty
            || request.Variants is null
            || request.Variants.Count is < 2 or > 4
        )
            return BadRequest(
                new ProblemDetails
                {
                    Detail = "Provide an idempotency key and two to four comparison variants.",
                }
            );
        var prefix = $"experiment:{key}:";
        var existing = await db
            .GenerationJobs.AsNoTracking()
            .Where(j => j.ProductId == productId && j.IdempotencyKey.StartsWith(prefix))
            .ToArrayAsync(ct);
        if (existing.Length > 0)
            return Accepted(new { ExperimentId = key, Jobs = existing.Select(j => j.Id) });
        var product =
            await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new NotFoundException("Product was not found.");
        var originalVersion = Convert.ToBase64String(product.RowVersion);
        var originalDocuments = await DocumentVersions(productId, ct);
        var jobs = new List<GenerationJob>();
        var retrieved =
            new Dictionary<string, (IReadOnlyList<KnowledgeSearchResult> Sources, long Duration)>();
        for (var index = 0; index < request.Variants.Count; index++)
        {
            var variant = request.Variants[index];
            var command = new GenerateDraftCommand(
                productId,
                request.Language,
                prefix + index,
                $"experiment:{key}",
                TopK: request.TopK,
                Model: variant.Model,
                IncludeFacts: request.IncludeFacts,
                RetrievalMode: variant.RetrievalMode
            );
            ContentGenerationService.Validate(command, settings.Value);
            var mode = ContentGenerationService.ResolveRetrievalMode(command);
            var modeKey = mode.ToString();
            if (!retrieved.TryGetValue(modeKey, out var evidence))
            {
                var timer = Stopwatch.StartNew();
                IReadOnlyList<KnowledgeSearchResult> sources = [];
                if (mode != RetrievalMode.None)
                {
                    var query = string.Join(
                        " | ",
                        new[] { product.Sku, product.Name, product.Brand }.Concat(
                            request.IncludeFacts
                                ? product.Attributes.Select(a => $"{a.Name}: {a.Value} {a.Unit}")
                                : []
                        )
                    );
                    sources = await search.SearchAsync(
                        new(query[..Math.Min(2000, query.Length)], request.TopK, productId, mode),
                        ct
                    );
                    if (sources.Count == 0)
                        throw new ConflictException(
                            "No source evidence matched a comparison variant. Adjust its retrieval settings."
                        );
                }
                evidence = (sources, timer.ElapsedMilliseconds);
                retrieved.Add(modeKey, evidence);
            }
            var context = new ProductContentContext(
                product.Sku,
                product.Name,
                product.Brand,
                request.IncludeFacts
                    ? product
                        .Attributes.Select(a => new ProductFact(a.Name, a.Value, a.Unit))
                        .ToArray()
                    : [],
                evidence
                    .Sources.Select(s => new GroundingExcerpt(
                        s.Citation,
                        s.Text,
                        s.DocumentId,
                        s.ChunkId,
                        s.DocumentRevision,
                        s.ChunkRevision
                    ))
                    .ToArray(),
                request.IncludeFacts
            );
            command = command with
            {
                FrozenContext = context,
                FrozenKnowledge = evidence.Sources,
                FrozenOptions = new(
                    request.Language,
                    settings.Value.PromptVersion,
                    variant.Model,
                    settings.Value.Temperature,
                    settings.Value.Seed,
                    settings.Value.MaxOutputTokens
                ),
                FrozenRetrievalDurationMs = evidence.Duration,
                ExperimentId = key,
            };
            jobs.Add(
                GenerationJob.Queue(
                    productId,
                    command.IdempotencyKey,
                    JsonSerializer.Serialize(command),
                    User.FindFirstValue(ClaimTypes.NameIdentifier)!
                )
            );
        }
        var currentVersion = await db
            .Products.Where(p => p.Id == productId)
            .Select(p => p.RowVersion)
            .SingleAsync(ct);
        if (
            Convert.ToBase64String(currentVersion) != originalVersion
            || await DocumentVersions(productId, ct) != originalDocuments
        )
            throw new ConflictException(
                "Product facts or sources changed while preparing the comparison. Retry with the updated inputs."
            );
        db.GenerationJobs.AddRange(jobs);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error)
            when (error.InnerException
                    is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 }
            )
        {
            return Accepted(new { ExperimentId = key });
        }
        return Accepted(new { ExperimentId = key, Jobs = jobs.Select(j => j.Id) });
    }

    [HttpGet("api/products/{productId:guid}/experiments")]
    public async Task<IActionResult> List(Guid productId, CancellationToken ct)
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
        return Ok(
            jobs.Select(job =>
            {
                var command = JsonSerializer.Deserialize<GenerateDraftCommand>(job.CommandJson)!;
                generations.TryGetValue(job.IdempotencyKey, out var generation);
                return new
                {
                    command.ExperimentId,
                    JobId = job.Id,
                    job.Status,
                    job.Stage,
                    job.DraftId,
                    job.ErrorMessage,
                    command.Model,
                    command.RetrievalMode,
                    command.Language,
                    job.CreatedAt,
                    Metadata = generation is null ? null : GenerationMetadataMapper.Map(generation),
                };
            })
        );
    }

    private async Task<string> DocumentVersions(Guid productId, CancellationToken ct)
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

public sealed record ExperimentVariant(string Model, string RetrievalMode);

public sealed record ExperimentRequest(
    string Language,
    bool IncludeFacts,
    int TopK,
    IReadOnlyList<ExperimentVariant> Variants
);
