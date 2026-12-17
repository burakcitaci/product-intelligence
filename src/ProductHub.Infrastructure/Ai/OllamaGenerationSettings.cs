namespace ProductHub.Infrastructure.Ai;

public sealed class OllamaGenerationSettings
{
    public Uri Endpoint { get; init; } = new("http://localhost:11434");
    public int TimeoutSeconds { get; init; } = 120;
}
