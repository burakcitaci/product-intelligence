using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Content;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class DraftWorkspaceController(IDraftWorkspaceReader reader) : ControllerBase
{
    [HttpGet("api/products/{productId:guid}/draft-workspace")]
    public async Task<IActionResult> Get(
        Guid productId,
        int page = 1,
        int pageSize = 25,
        Guid? draftId = null,
        CancellationToken ct = default
    )
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(
                new ProblemDetails
                {
                    Detail = "Page must be positive and page size between 1 and 100.",
                }
            );
        var result = await reader.ReadAsync(productId, page, pageSize, draftId, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
