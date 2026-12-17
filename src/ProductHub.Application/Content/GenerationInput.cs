using ProductHub.Application.Knowledge;
using ProductHub.Domain.Knowledge;
using ProductHub.Domain.Products;

namespace ProductHub.Application.Content;

internal static class GenerationInput
{
    public static SearchKnowledgeQuery SearchQuery(
        Product product, bool includeFacts, int topK, RetrievalMode mode)
    {
        var query = string.Join(" | ", new[] { product.Sku, product.Name, product.Brand }.Concat(
            includeFacts ? product.Attributes.Select(x => $"{x.Name}: {x.Value} {x.Unit}") : []));
        return new(query[..Math.Min(query.Length, 2000)], topK, product.Id, mode);
    }

    public static ProductContentContext Context(
        Product product, bool includeFacts, IReadOnlyList<KnowledgeSearchResult> sources) =>
        new(product.Sku, product.Name, product.Brand,
            includeFacts ? product.Attributes.Select(x => new ProductFact(x.Name, x.Value, x.Unit)).ToArray() : [],
            sources.Select(x => new GroundingExcerpt(
                x.Citation, x.Text, x.DocumentId, x.ChunkId, x.DocumentRevision, x.ChunkRevision)).ToArray(),
            includeFacts);
}
