using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ProductHub.Application.Content;
using ProductHub.Infrastructure.Ai;
using ProductHub.Infrastructure.Knowledge;

namespace ProductHub.Infrastructure.Content;

internal sealed class GenerationReadinessProbe(
    IHttpClientFactory clients, IOptions<AiSettings> ai,
    IOptions<OllamaGenerationSettings> ollama, IOptions<KnowledgeProviderSettings> rag
) : IGenerationReadinessProbe
{
    public async Task<GenerationReadiness> CheckAsync(CancellationToken ct)
    {
        var generation = ReadModels(ollama.Value.Endpoint, ct);
        var embeddings = ReadModels(rag.Value.OllamaEndpoint, ct);
        var vector = CheckVector(ct);
        await Task.WhenAll(generation, embeddings, vector);
        bool Installed(HashSet<string>? names, string model) =>
            names is not null && (names.Contains(model) || names.Contains(model + ":latest"));
        var embeddingAvailable = Installed(embeddings.Result, rag.Value.EmbeddingModel);
        return new(
            ai.Value.Model,
            ai.Value.Models.Select(name => new ModelAvailability(name, Installed(generation.Result, name))).ToArray(),
            generation.Result is not null, embeddingAvailable && vector.Result,
            rag.Value.EmbeddingModel, embeddingAvailable, vector.Result);
    }

    private async Task<HashSet<string>?> ReadModels(Uri endpoint, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(4);
            using var data = await client.GetFromJsonAsync<JsonDocument>(
                new Uri(endpoint, "api/tags"),
                ct
            );
            return data!
                .RootElement.GetProperty("models")
                .EnumerateArray()
                .Select(x => x.GetProperty("name").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception error)
            when (error is HttpRequestException or JsonException
                || error is OperationCanceledException && !ct.IsCancellationRequested
            )
        {
            return null;
        }
    }

    private async Task<bool> CheckVector(CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(4);
            using var response = await client.GetAsync(
                new Uri(rag.Value.QdrantEndpoint, "healthz"),
                ct
            );
            return response.IsSuccessStatusCode;
        }
        catch (Exception error)
            when (error is HttpRequestException
                || error is OperationCanceledException && !ct.IsCancellationRequested
            )
        {
            return false;
        }
    }
}
