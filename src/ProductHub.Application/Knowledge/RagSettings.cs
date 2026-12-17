namespace ProductHub.Application.Knowledge;

public sealed class RagSettings
{
    public const string SectionName = "Rag";
    public int ChunkSize { get; init; } = 1200;
    public int ChunkOverlap { get; init; } = 200;
    public int MaxUploadBytes { get; init; } = 10 * 1024 * 1024;
}
