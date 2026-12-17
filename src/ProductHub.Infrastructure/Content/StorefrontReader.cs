using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Domain.Content;
using ProductHub.Domain.Products;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Content;

internal sealed class StorefrontReader(ProductHubDbContext db) : IStorefrontReader
{
    public async Task<StorefrontPage> ListAsync(
        Guid catalogId, string language, int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await db.Products.CountAsync(p => p.CatalogId == catalogId, cancellationToken);
        var products = await db
            .Products.AsNoTracking()
            .Where(x => x.CatalogId == catalogId)
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var ids = products.Select(x => x.Id).ToArray();
        var current = await db
            .ContentDrafts.AsNoTracking()
            .Where(x =>
                ids.Contains(x.ProductId)
                && x.Status == ContentDraftStatus.Approved
                && x.IsCurrent
                && x.Language == language
            )
            .ToDictionaryAsync(x => x.ProductId, cancellationToken);
        return new(products.Select(x => Map(x, current.GetValueOrDefault(x.Id))).ToArray(), total);
    }

    private static StorefrontProductResponse Map(Product product, ContentDraft? draft) =>
        new(
            product.Id,
            product.Sku,
            product.Name,
            product.Brand,
            product.Attributes.Select(x => new StorefrontAttribute(x.Name, x.Value, x.Unit)).ToArray(),
            draft is null
                ? null
                : new(
                    draft.Title,
                    draft.ShortDescription,
                    draft.LongDescription,
                    draft.Highlights,
                    draft.Language
                )
        );
}
