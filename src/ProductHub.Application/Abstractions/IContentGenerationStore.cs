using ProductHub.Domain.Content;
using ProductHub.Domain.Products;

namespace ProductHub.Application.Abstractions;

public interface IContentGenerationStore
{
    Task<Product?> GetProductAsync(Guid productId, CancellationToken cancellationToken);
    Task<AiGeneration?> GetGenerationAsync(
        Guid productId,
        string idempotencyKey,
        CancellationToken cancellationToken
    );
    Task<ContentDraft?> GetDraftByGenerationAsync(
        Guid generationId,
        CancellationToken cancellationToken
    );
    Task AddGenerationAsync(AiGeneration generation, CancellationToken cancellationToken);
    Task AddDraftAsync(ContentDraft draft, CancellationToken cancellationToken);
    Task RecordFailureAsync(AiGeneration generation, string errorCode, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
