using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;
using ProductHub.Domain.Knowledge;
using ProductHub.Domain.Products;

namespace ProductHub.Application.Content;

public interface IGenerationComparisonStore
{
    Task<Guid[]> FindJobsAsync(Guid productId, string prefix, CancellationToken ct);
    Task<Product?> ReadProductAsync(Guid productId, CancellationToken ct);
    Task<string> ReadDocumentRevisionAsync(Guid productId, CancellationToken ct);
    Task<Guid[]> SaveAsync(
        Product product, string documentRevision, string prefix, IReadOnlyList<GenerationJob> jobs,
        CancellationToken ct);
    Task<ComparisonJob[]> ListAsync(Guid productId, CancellationToken ct);
}

public sealed record ComparisonQueued(Guid ExperimentId, Guid[] Jobs);

public sealed record ComparisonJob(
    Guid? ExperimentId, Guid JobId, string Status, string Stage, Guid? DraftId, string? ErrorMessage,
    string? Model, string? RetrievalMode, string Language, DateTimeOffset CreatedAt,
    AiGenerationMetadataDto? Metadata);

public sealed class GenerationComparisonService(
    IGenerationComparisonStore store, KnowledgeSearchService search, IOptions<AiSettings> settings)
{
    public async Task<ComparisonQueued> CreateAsync(
        Guid productId, Guid key, ExperimentRequest request, string requestedBy, CancellationToken ct)
    {
        if (key == Guid.Empty || request.Variants is null || request.Variants.Count is < 2 or > 4)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["comparison"] = ["Provide an idempotency key and two to four comparison variants."],
            });
        var prefix = $"experiment:{key}:";
        var existing = await store.FindJobsAsync(productId, prefix, ct);
        if (existing.Length > 0)
            return new(key, existing);
        var product = await store.ReadProductAsync(productId, ct)
            ?? throw new NotFoundException("Product was not found.");
        var originalDocuments = await store.ReadDocumentRevisionAsync(productId, ct);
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
                    sources = await search.SearchAsync(
                        GenerationInput.SearchQuery(product, request.IncludeFacts, request.TopK, mode), ct);
                    if (sources.Count == 0)
                        throw new ConflictException(
                            "No source evidence matched a comparison variant. Adjust its retrieval settings."
                        );
                }
                evidence = (sources, timer.ElapsedMilliseconds);
                retrieved.Add(modeKey, evidence);
            }
            var context = GenerationInput.Context(product, request.IncludeFacts, evidence.Sources);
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
                    requestedBy
                )
            );
        }
        return new(key, await store.SaveAsync(product, originalDocuments, prefix, jobs, ct));
    }
}

public sealed record ExperimentVariant(string Model, string RetrievalMode);

public sealed record ExperimentRequest(
    string Language,
    bool IncludeFacts,
    int TopK,
    IReadOnlyList<ExperimentVariant> Variants
);
