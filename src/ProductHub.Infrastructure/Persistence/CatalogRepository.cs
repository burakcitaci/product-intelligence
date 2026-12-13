using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Abstractions;
using ProductHub.Application.Catalogs;
using ProductHub.Application.Products;
using ProductHub.Domain.Catalogs;
using ProductHub.Domain.Content;

namespace ProductHub.Infrastructure.Persistence;

internal sealed class CatalogRepository(ProductHubDbContext dbContext) : ICatalogRepository
{
    public Task AddAsync(Catalog catalog, CancellationToken cancellationToken) =>
        dbContext.Catalogs.AddAsync(catalog, cancellationToken).AsTask();

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Catalogs.AnyAsync(x => x.Id == id, cancellationToken);

    public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken) =>
        dbContext.Catalogs.AnyAsync(x => x.Name == name, cancellationToken);

    public async Task<IReadOnlyList<(Catalog Catalog, int ProductCount)>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        var rows = await dbContext
            .Catalogs.AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                Catalog = x,
                Count = dbContext.Products.Count(p => p.CatalogId == x.Id),
            })
            .ToListAsync(cancellationToken);
        return rows.Select(x => (x.Catalog, x.Count)).ToArray();
    }

    public async Task<ReviewQueueResult> GetReviewQueueAsync(
        Guid catalogId,
        string language,
        string filter,
        string search,
        int page,
        int pageSize,
        CancellationToken ct
    )
    {
        var pattern = search.Trim().ToLowerInvariant();
        var query = dbContext.Database.SqlQuery<QueueSummary>(
            $"""
            SELECT p.Id, p.Sku,
                (SELECT COUNT(*) FROM ContentDrafts d WHERE d.ProductId = p.Id AND d.Language = {language} AND d.Status = N'PendingReview') AS PendingCount,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM ContentDrafts d WHERE d.ProductId = p.Id AND d.Language = {language} AND d.IsCurrent = 1 AND d.Status = N'Approved') THEN 0 ELSE 1 END AS bit) AS MissingLanguage,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM OPENJSON(p.Attributes)) THEN 0 ELSE 1 END AS bit) AS MissingFacts,
                CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM ContentDrafts d JOIN AiGenerations g ON g.Id = d.GenerationId
                    WHERE d.ProductId = p.Id AND d.Language = {language} AND d.IsCurrent = 1 AND d.Status = N'Approved'
                      AND (p.UpdatedAt > g.StartedAt OR EXISTS (
                          SELECT 1 FROM OPENJSON(COALESCE(g.RetrievedSourcesJson, N'[]'))
                              WITH (DocumentId uniqueidentifier '$.DocumentId') evidence
                          LEFT JOIN KnowledgeDocuments kd ON kd.Id = evidence.DocumentId
                          WHERE kd.Id IS NULL OR kd.SupersededByDocumentId IS NOT NULL
                      ))
                ) THEN 1 ELSE 0 END AS bit) AS StaleContent
            FROM Products p
            WHERE p.CatalogId = {catalogId}
              AND ({pattern} = N'' OR CHARINDEX({pattern}, LOWER(p.Name)) > 0 OR CHARINDEX({pattern}, LOWER(p.Sku)) > 0 OR CHARINDEX({pattern}, LOWER(p.Brand)) > 0)
            """
        );
        var counts =
            await query
                .GroupBy(x => 1)
                .Select(group => new ReviewQueueCounts(
                    group.Count(),
                    group.Count(x => x.PendingCount > 0),
                    group.Count(x => x.MissingLanguage),
                    group.Count(x => x.MissingFacts),
                    group.Count(x => x.StaleContent)
                ))
                .SingleOrDefaultAsync(ct)
            ?? new ReviewQueueCounts(0, 0, 0, 0, 0);
        var filtered = filter switch
        {
            "pending" => query.Where(x => x.PendingCount > 0),
            "missing-language" => query.Where(x => x.MissingLanguage),
            "missing-facts" => query.Where(x => x.MissingFacts),
            "stale" => query.Where(x => x.StaleContent),
            _ => query,
        };
        var total = await filtered.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var keys = await filtered
            .OrderBy(x => x.Sku)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArrayAsync(ct);
        var ids = keys.Select(x => x.Id).ToArray();
        var products = await dbContext
            .Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        var rows = keys.Select(key =>
            {
                var p = products[key.Id];
                return new ReviewQueueRow(
                    new ProductDto(
                        p.Id,
                        p.Sku,
                        p.Name,
                        p.Brand,
                        p.CatalogId,
                        p.CategoryId,
                        p.Attributes.Select(a => new ProductAttributeData(a.Name, a.Value, a.Unit))
                            .ToArray(),
                        p.CreatedAt,
                        p.UpdatedAt,
                        Convert.ToBase64String(p.RowVersion)
                    ),
                    key.PendingCount,
                    key.MissingLanguage,
                    key.MissingFacts,
                    key.StaleContent
                );
            })
            .ToArray();
        return new(rows, counts, total, page, pageSize);
    }

    private sealed class QueueSummary
    {
        public Guid Id { get; set; }
        public string Sku { get; set; } = "";
        public int PendingCount { get; set; }
        public bool MissingLanguage { get; set; }
        public bool MissingFacts { get; set; }
        public bool StaleContent { get; set; }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
