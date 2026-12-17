using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProductHub.Application.Abstractions;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;
using ProductHub.Domain.Content;

namespace ProductHub.Application.Content;

public sealed class ContentGenerationService(
    IContentGenerationStore store,
    IContentGenerator generator,
    IOptions<AiSettings> settings,
    ILogger<ContentGenerationService> logger,
    KnowledgeSearchService? knowledgeSearch = null
)
{
    public async Task<ContentDraftDto> GenerateAsync(
        GenerateDraftCommand command,
        CancellationToken cancellationToken,
        Func<string, CancellationToken, Task>? progress = null
    )
    {
        var options = settings.Value;
        Validate(command, options);
        command = command with { IdempotencyKey = command.IdempotencyKey.Trim() };
        var retrievalMode = ResolveRetrievalMode(command);
        var useRag = retrievalMode != RetrievalMode.None;
        var product =
            await store.GetProductAsync(command.ProductId, cancellationToken)
            ?? throw new NotFoundException($"Product '{command.ProductId}' was not found.");

        if (
            await store.GetGenerationAsync(
                command.ProductId,
                command.IdempotencyKey,
                cancellationToken
            ) is
            { } existing
        )
        {
            var existingDraft = await store.GetDraftByGenerationAsync(
                existing.Id,
                cancellationToken
            );
            if (existingDraft is not null)
                return DraftQueries.Map(existingDraft);
            throw new ConflictException(
                existing.Status == AiGenerationStatus.InProgress
                    ? "A generation with this idempotency key is already in progress."
                    : "This idempotency key was already used by a failed generation. Use a new key to retry."
            );
        }

        var selectedModel = string.IsNullOrWhiteSpace(command.Model)
            ? options.Model
            : command.Model.Trim();
        var generation = AiGeneration.Start(
            product.Id,
            command.IdempotencyKey,
            options.Provider,
            selectedModel,
            command.FrozenOptions?.PromptVersion ?? options.PromptVersion,
            NormalizeLanguage(command.Language),
            retrievalMode switch
            {
                RetrievalMode.Graph => GroundingMode.GraphRag,
                RetrievalMode.Advanced => GroundingMode.AdvancedRag,
                RetrievalMode.Naive => GroundingMode.Rag,
                _ => command.IncludeFacts ? GroundingMode.FactsOnly : GroundingMode.IdentityOnly,
            },
            command.CorrelationId,
            useRag ? command.TopK : null,
            includeFacts: command.IncludeFacts
        );
        generation.RecordParameters(
            JsonSerializer.Serialize(
                new GenerationParametersDto(
                    GeneratedContentContract.Version,
                    command.FrozenOptions?.Temperature ?? options.Temperature,
                    command.FrozenOptions is null ? options.Seed : command.FrozenOptions.Seed,
                    command.FrozenOptions?.MaxOutputTokens ?? options.MaxOutputTokens
                )
            )
        );
        await store.AddGenerationAsync(generation, cancellationToken);
        try
        {
            await store.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateIdempotencyKeyException)
        {
            throw new ConflictException("A generation with this idempotency key already exists.");
        }

        try
        {
            if (progress is not null)
                await progress("Retrieving", cancellationToken);
            IReadOnlyList<KnowledgeSearchResult> knowledge = [];
            if (useRag)
            {
                if (knowledgeSearch is null && command.FrozenKnowledge is null)
                {
                    generation.RecordRetrievalFailure(0, "rag-not-configured");
                    throw new ContentGenerationException(
                        "rag-not-configured",
                        "Knowledge retrieval is not configured."
                    );
                }
                var retrieval = Stopwatch.StartNew();
                try
                {
                    knowledge = command.FrozenKnowledge
                        ?? await knowledgeSearch!.SearchAsync(
                            GenerationInput.SearchQuery(product, command.IncludeFacts, command.TopK, retrievalMode),
                            cancellationToken);
                    retrieval.Stop();
                    if (knowledge.Count == 0)
                    {
                        generation.RecordRetrievalFailure(
                            retrieval.ElapsedMilliseconds,
                            "rag-no-context"
                        );
                        throw new ContentGenerationException(
                            "rag-no-context",
                            "No completed knowledge document matched this product. Upload product knowledge or generate with facts only."
                        );
                    }
                    var sources = knowledge
                        .Select(x => new RetrievalSourceDto(
                            x.DocumentId,
                            x.FileName,
                            x.Citation,
                            x.Score,
                            x.GraphHops,
                            x.GraphPath,
                            x.DocumentRevision,
                            x.ChunkRevision,
                            x.RetrievalVersion,
                            x.DenseCandidateCount,
                            x.LexicalCandidateCount,
                            x.GraphRevision,
                            x.GraphCacheHit,
                            x.GraphConcepts
                        ))
                        .ToArray();
                    generation.RecordRetrieval(
                        command.FrozenRetrievalDurationMs ?? retrieval.ElapsedMilliseconds,
                        knowledge.Count,
                        knowledge.Select(x => x.DocumentId).Distinct().Count(),
                        JsonSerializer.Serialize(sources)
                    );
                    await store.SaveChangesAsync(cancellationToken);
                }
                catch (ContentGenerationException)
                {
                    throw;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    retrieval.Stop();
                    generation.RecordRetrievalFailure(
                        retrieval.ElapsedMilliseconds,
                        "rag-retrieval-failed"
                    );
                    throw new ContentGenerationException(
                        "rag-retrieval-failed",
                        "Knowledge retrieval failed; the draft was not generated.",
                        exception
                    );
                }
            }
            var context = command.FrozenContext
                ?? GenerationInput.Context(product, command.IncludeFacts, knowledge);
            if (progress is not null)
                await progress("Generating", cancellationToken);
            var generated = await generator.GenerateAsync(
                context,
                new GenerationOptions(
                    generation.Language,
                    generation.PromptVersion,
                    generation.Model,
                    command.FrozenOptions?.Temperature ?? options.Temperature,
                    command.FrozenOptions is null ? options.Seed : command.FrozenOptions.Seed,
                    command.FrozenOptions?.MaxOutputTokens ?? options.MaxOutputTokens
                ),
                cancellationToken
            );
            if (progress is not null)
                await progress("Validating", cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            GeneratedContentContract.Validate(generated);

            var draft = ContentDraft.Create(
                product.Id,
                generation.Language,
                generated.Title,
                generated.ShortDescription,
                generated.LongDescription,
                generated.Highlights,
                generation.Id
            );
            draft.RecordClaimReview(
                JsonSerializer.Serialize(ClaimReview.Assess(generated, context))
            );
            generation.Complete(generated.InputTokens, generated.OutputTokens);
            draft.RecordRevision("AI", null);
            await store.AddDraftAsync(draft, cancellationToken);
            await store.SaveChangesAsync(cancellationToken);
            return DraftQueries.Map(draft);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await PersistFailureAsync(generation, "cancelled");
            throw;
        }
        catch (ContentGenerationException exception)
        {
            await PersistFailureAsync(generation, exception.ErrorCode);
            throw new GenerationUnavailableException(
                exception.ErrorCode,
                exception.Message,
                exception
            );
        }
        catch (ArgumentException exception)
        {
            await PersistFailureAsync(generation, "invalid-output");
            throw new GenerationUnavailableException(
                "invalid-output",
                "The model returned invalid product content.",
                exception
            );
        }
        catch (Exception)
        {
            await PersistFailureAsync(generation, "generation-failed");
            throw;
        }
    }

    private async Task PersistFailureAsync(AiGeneration generation, string errorCode)
    {
        try
        {
            await store.RecordFailureAsync(generation, errorCode, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to persist generation failure {GenerationId} with code {ErrorCode}.",
                generation.Id,
                errorCode
            );
        }
    }

    public static void Validate(GenerateDraftCommand command, AiSettings settings)
    {
        var errors = new Dictionary<string, string[]>();
        if (command.ProductId == Guid.Empty)
            errors["productId"] = ["Product id is required."];
        if (
            string.IsNullOrWhiteSpace(command.IdempotencyKey)
            || command.IdempotencyKey.Trim().Length > 100
        )
            errors["idempotencyKey"] =
            [
                "Idempotency-Key is required and must not exceed 100 characters.",
            ];
        if (command.Language?.Trim().ToLowerInvariant() is not ("de" or "en"))
            errors["language"] = ["Language must be 'de' or 'en'."];
        if (
            command.RetrievalMode is not null
            && !new[] { "none", "naive", "advanced", "graph" }.Contains(
                command.RetrievalMode.Trim().ToLowerInvariant()
            )
        )
            errors["retrievalMode"] = ["Retrieval mode must be None, Naive, Advanced, or Graph."];
        if (ResolveRetrievalMode(command) != RetrievalMode.None && command.TopK is < 1 or > 20)
            errors["topK"] = ["Top-K must be between 1 and 20."];
        var selectedModel = string.IsNullOrWhiteSpace(command.Model)
            ? settings.Model
            : command.Model.Trim();
        if (!settings.Models.Contains(selectedModel, StringComparer.OrdinalIgnoreCase))
            errors["model"] = ["Select a supported AI model."];
        if (errors.Count > 0)
            throw new ValidationException(errors);
    }

    public static RetrievalMode ResolveRetrievalMode(GenerateDraftCommand command) =>
        command.RetrievalMode?.Trim().ToLowerInvariant() switch
        {
            "graph" => RetrievalMode.Graph,
            "advanced" => RetrievalMode.Advanced,
            "naive" => RetrievalMode.Naive,
            "none" => RetrievalMode.None,
            _ => command.UseRag ? RetrievalMode.Naive : RetrievalMode.None,
        };

    private static string NormalizeLanguage(string language) => language.Trim().ToLowerInvariant();

}

public sealed class DuplicateIdempotencyKeyException(Exception innerException)
    : Exception("Duplicate idempotency key.", innerException);
