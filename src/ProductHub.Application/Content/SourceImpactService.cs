using ProductHub.Domain.Content;

namespace ProductHub.Application.Content;

public interface ISourceImpactReader
{
    Task<SourceImpactDraft[]> ReadAsync(Guid productId, Guid documentId, CancellationToken ct);
    Task<AiGeneration> ReadGenerationAsync(Guid id, CancellationToken ct);
}

public sealed record SourceImpactDraft(Guid Id, string Title, string Language, Guid GenerationId);

public sealed class SourceImpactService(ISourceImpactReader reader, IGenerationJobService jobs)
{
    // Each draft gets a durable key so retries can resume after a partial batch.
    public async Task<IReadOnlyList<GenerationJobDto>> RegenerateAsync(
        Guid productId, Guid documentId, Guid key, string requestedBy, string correlationId,
        CancellationToken ct)
    {
        var affected = await reader.ReadAsync(productId, documentId, ct);
        var queued = new List<GenerationJobDto>();
        foreach (var draft in affected)
        {
            var generation = await reader.ReadGenerationAsync(draft.GenerationId, ct);
            var metadata = GenerationMetadataMapper.Map(generation);
            queued.Add(
                await jobs.EnqueueAsync(
                    new(
                        productId,
                        draft.Language,
                        $"source:{key}:{draft.Id}",
                        correlationId,
                        TopK: metadata.RequestedTopK ?? 5,
                        Model: generation.Model,
                        IncludeFacts: generation.IncludeFacts,
                        RetrievalMode: metadata.RetrievalMode
                    ),
                    requestedBy,
                    ct
                )
            );
        }
        return queued;
    }
}
