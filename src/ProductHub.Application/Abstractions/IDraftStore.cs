using ProductHub.Domain.Content;
using ProductHub.Domain.Products;

namespace ProductHub.Application.Abstractions;

public interface IDraftStore
{
    Task<Product?> GetProductAsync(Guid productId, CancellationToken cancellationToken);
    Task<ContentDraft?> GetDraftAsync(Guid draftId, CancellationToken cancellationToken);
    Task<ContentDraft?> GetDraftForUpdateAsync(Guid draftId, CancellationToken cancellationToken);
    Task<AiGeneration?> GetGenerationByIdAsync(
        Guid generationId,
        CancellationToken cancellationToken
    );
    Task<IReadOnlyList<ContentDraft>> ListDraftsAsync(
        Guid productId,
        CancellationToken cancellationToken
    );
    Task AddDraftAsync(ContentDraft draft, CancellationToken cancellationToken);
    Task PublishAsync(ContentDraft draft, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
