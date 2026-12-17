using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Content;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize, Route("api/storefront")]
public sealed class StorefrontController(IStorefrontReader reader) : ControllerBase
{
    [HttpGet("catalogs/{catalogId:guid}/products")]
    public async Task<ActionResult<IReadOnlyList<StorefrontProductResponse>>> List(
        Guid catalogId,
        [FromQuery] string language = "de",
        CancellationToken cancellationToken = default,
        int page = 1,
        int pageSize = 24
    )
    {
        language = language.Trim().ToLowerInvariant();
        if (language is not ("de" or "en"))
            return BadRequest(
                new ProblemDetails
                {
                    Title = "Unsupported language",
                    Detail = "Language must be 'de' or 'en'.",
                }
            );
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new ProblemDetails { Detail = "Invalid page or page size." });
        var result = await reader.ListAsync(catalogId, language, page, pageSize, cancellationToken);
        Response.Headers["X-Total-Count"] = result.TotalCount.ToString();
        return Ok(result.Items);
    }
}
