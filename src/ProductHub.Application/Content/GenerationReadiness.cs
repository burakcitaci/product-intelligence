namespace ProductHub.Application.Content;

public interface IGenerationReadinessProbe
{
    Task<GenerationReadiness> CheckAsync(CancellationToken ct);
}

public sealed record ModelAvailability(string Name, bool Available);

public sealed record GenerationReadiness(
    string DefaultModel, IReadOnlyList<ModelAvailability> Models, bool GenerationAvailable,
    bool RetrievalAvailable, string EmbeddingModel, bool EmbeddingAvailable, bool VectorAvailable);
