using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Route("api")]
public sealed class KnowledgeController(
    DocumentIngestionService ingestion,
    IDocumentIngestionQueue queue,
    KnowledgeSearchService search
) : ControllerBase
{
    [HttpPost("documents"), Consumes("multipart/form-data"), RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<DocumentDto>> Upload(
        IFormFile file,
        [FromForm] Guid productId,
        CancellationToken ct
    )
    {
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        var document = await ingestion.IngestAsync(
            new(productId, file.FileName, file.ContentType, buffer.ToArray()),
            ct
        );
        return CreatedAtAction(nameof(GetDocument), new { id = document.Id }, document);
    }

    [HttpPost("document-jobs"), Consumes("multipart/form-data"), RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<DocumentDto>> Enqueue(
        IFormFile file,
        [FromForm] Guid productId,
        CancellationToken ct
    )
    {
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        var document = await queue.EnqueueAsync(
            new(productId, file.FileName, file.ContentType, buffer.ToArray()),
            ct
        );
        return AcceptedAtAction(nameof(GetDocument), new { id = document.Id }, document);
    }

    [HttpPost("products/{productId:guid}/documents/{id:guid}/retry")]
    public Task<DocumentDto> Retry(Guid productId, Guid id, CancellationToken ct) =>
        queue.RetryAsync(productId, id, ct);

    [HttpGet("documents/{id:guid}")]
    public Task<DocumentDto> GetDocument(Guid id, CancellationToken ct) =>
        ingestion.GetAsync(id, ct);

    [HttpGet("products/{productId:guid}/documents")]
    public Task<IReadOnlyList<DocumentDto>> ListDocuments(Guid productId, CancellationToken ct) =>
        ingestion.ListAsync(productId, ct);

    [HttpPost("products/{productId:guid}/documents/{id:guid}/supersede")]
    public Task<DocumentDto> Supersede(
        Guid productId,
        Guid id,
        SupersedeDocumentRequest request,
        CancellationToken ct
    ) => ingestion.SupersedeAsync(productId, id, request.ReplacementDocumentId, ct);

    [HttpDelete("products/{productId:guid}/documents/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteDocument(Guid productId, Guid id, CancellationToken ct)
    {
        await ingestion.DeleteAsync(productId, id, ct);
        return NoContent();
    }

    [HttpPost("knowledge/search")]
    public Task<IReadOnlyList<KnowledgeSearchResult>> Search(
        SearchKnowledgeRequest request,
        CancellationToken ct
    )
    {
        var mode = request.Mode.Trim();
        if (
            !new[] { "Naive", "Advanced", "Graph" }.Contains(mode, StringComparer.OrdinalIgnoreCase)
        )
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    ["mode"] = ["Mode must be Naive, Advanced, or Graph."],
                }
            );
        return search.SearchAsync(
            new(
                request.Query,
                request.Limit,
                request.ProductId,
                Enum.Parse<RetrievalMode>(mode, true)
            ),
            ct
        );
    }
}

public sealed record SearchKnowledgeRequest(
    string Query,
    int Limit = 5,
    Guid? ProductId = null,
    string Mode = "Naive"
);

public sealed record SupersedeDocumentRequest(Guid ReplacementDocumentId);
