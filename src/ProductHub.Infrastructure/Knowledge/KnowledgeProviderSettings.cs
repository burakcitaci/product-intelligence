namespace ProductHub.Infrastructure.Knowledge;

internal sealed class KnowledgeProviderSettings
{
    public Uri OllamaEndpoint { get; init; } = new("http://localhost:11434");
    public string EmbeddingModel { get; init; } = "nomic-embed-text";
    public Uri QdrantEndpoint { get; init; } = new("http://localhost:6333");
    public string CollectionName { get; init; } = "product-knowledge";
    public int VectorSize { get; init; } = 768;
}
