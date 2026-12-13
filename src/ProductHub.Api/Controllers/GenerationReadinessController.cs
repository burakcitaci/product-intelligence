using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ProductHub.Application.Content;
using ProductHub.Application.Knowledge;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Route("api/generation/readiness")]
public sealed class GenerationReadinessController(
    IHttpClientFactory clients,
    IOptions<AiSettings> ai,
    IOptions<RagSettings> rag
) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var generation = ReadModels(ai.Value.Endpoint, ct);
        var embeddings = ReadModels(rag.Value.OllamaEndpoint, ct);
        var vector = CheckVector(ct);
        await Task.WhenAll(generation, embeddings, vector);
        bool Installed(HashSet<string>? names, string model) =>
            names is not null && (names.Contains(model) || names.Contains(model + ":latest"));
        return Ok(
            new
            {
                DefaultModel = ai.Value.Model,
                Models = ai.Value.Models.Select(name => new
                {
                    Name = name,
                    Available = Installed(generation.Result, name),
                }),
                GenerationAvailable = generation.Result is not null,
                RetrievalAvailable = Installed(embeddings.Result, rag.Value.EmbeddingModel)
                    && vector.Result,
                EmbeddingModel = rag.Value.EmbeddingModel,
                EmbeddingAvailable = Installed(embeddings.Result, rag.Value.EmbeddingModel),
                VectorAvailable = vector.Result,
            }
        );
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
