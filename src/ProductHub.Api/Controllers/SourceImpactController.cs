using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class SourceImpactController(ProductHubDbContext db, IGenerationJobService jobs)
    : ControllerBase
{
    [HttpGet("api/products/{productId:guid}/documents/{documentId:guid}/impact")]
    public async Task<IActionResult> Get(Guid productId, Guid documentId, CancellationToken ct) =>
        Ok(await Read(productId, documentId, ct));

    [HttpPost("api/products/{productId:guid}/documents/{documentId:guid}/regenerate")]
    public async Task<IActionResult> Regenerate(
        Guid productId,
        Guid documentId,
        [FromHeader(Name = "Idempotency-Key")] Guid? key,
        CancellationToken ct
    )
    {
        if (key is null || key == Guid.Empty)
            return BadRequest(
                new ProblemDetails { Detail = "A valid idempotency key is required." }
            );
        var affected = await Read(productId, documentId, ct);
        var queued = new List<GenerationJobDto>();
        foreach (var draft in affected)
        {
            var generation = await db
                .AiGenerations.AsNoTracking()
                .SingleAsync(g => g.Id == draft.GenerationId, ct);
            var metadata = GenerationMetadataMapper.Map(generation);
            queued.Add(
                await jobs.EnqueueAsync(
                    new(
                        productId,
                        draft.Language,
                        $"source:{key}:{draft.Id}",
                        HttpContext.TraceIdentifier,
                        TopK: metadata.RequestedTopK ?? 5,
                        Model: generation.Model,
                        IncludeFacts: generation.IncludeFacts,
                        RetrievalMode: metadata.RetrievalMode
                    ),
                    User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                    ct
                )
            );
        }
        return Accepted(queued);
    }

    private async Task<ImpactRow[]> Read(Guid productId, Guid documentId, CancellationToken ct)
    {
        if (
            !await db.KnowledgeDocuments.AnyAsync(
                d => d.Id == documentId && d.ProductId == productId,
                ct
            )
        )
            throw new ProductHub.Application.Content.NotFoundException(
                "Document was not found for this product."
            );
        return await db
            .Database.SqlQuery<ImpactRow>(
                $"""
                SELECT d.Id, d.Title, d.Language, d.GenerationId
                FROM ContentDrafts d JOIN AiGenerations g ON d.GenerationId = g.Id
                WHERE d.ProductId = {productId} AND d.IsCurrent = 1 AND d.Status = N'Approved'
                  AND EXISTS (SELECT 1 FROM OPENJSON(COALESCE(g.RetrievedSourcesJson, N'[]'))
                      WITH (DocumentId uniqueidentifier '$.DocumentId') evidence WHERE evidence.DocumentId = {documentId})
                """
            )
            .ToArrayAsync(ct);
    }

    public sealed class ImpactRow
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string Language { get; set; } = "";
        public Guid GenerationId { get; set; }
    }
}
