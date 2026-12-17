using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Domain.Content;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Content;

internal sealed class SourceImpactReader(ProductHubDbContext db) : ISourceImpactReader
{
    public async Task<SourceImpactDraft[]> ReadAsync(Guid productId, Guid documentId, CancellationToken ct)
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
            .Database.SqlQuery<SourceImpactDraft>(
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

    public Task<AiGeneration> ReadGenerationAsync(Guid id, CancellationToken ct) =>
        db.AiGenerations.AsNoTracking().SingleAsync(g => g.Id == id, ct);
}
