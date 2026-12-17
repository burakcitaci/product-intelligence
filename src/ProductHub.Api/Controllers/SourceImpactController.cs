using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Content;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class SourceImpactController(ISourceImpactReader reader, SourceImpactService service)
    : ControllerBase
{
    [HttpGet("api/products/{productId:guid}/documents/{documentId:guid}/impact")]
    public async Task<IActionResult> Get(Guid productId, Guid documentId, CancellationToken ct) =>
        Ok(await reader.ReadAsync(productId, documentId, ct));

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
        return Accepted(await service.RegenerateAsync(
            productId, documentId, key.Value, User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            HttpContext.TraceIdentifier, ct));
    }
}
