namespace ProductHub.Application.Content;

public interface IStorefrontReader
{
    Task<StorefrontPage> ListAsync(Guid catalogId, string language, int page, int pageSize, CancellationToken ct);
}

public sealed record StorefrontPage(IReadOnlyList<StorefrontProductResponse> Items, int TotalCount);
public sealed record StorefrontAttribute(string Name, string Value, string? Unit);

public sealed record StorefrontProductResponse(
    Guid Id,
    string Sku,
    string Name,
    string Brand,
    IReadOnlyList<StorefrontAttribute> Attributes,
    ApprovedContentResponse? ApprovedContent
);

public sealed record ApprovedContentResponse(
    string Title,
    string ShortDescription,
    string LongDescription,
    IReadOnlyList<string> Highlights,
    string Language
);
