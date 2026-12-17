using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Content;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class GenerationExperimentsController(
    GenerationComparisonService service, IGenerationComparisonStore store) : ControllerBase
{
    [HttpPost("api/products/{productId:guid}/experiments")]
    public async Task<IActionResult> Create(
        Guid productId,
        ExperimentRequest request,
        [FromHeader(Name = "Idempotency-Key")] Guid? key,
        CancellationToken ct
    )
    {
        if (
            key is null
            || key == Guid.Empty
            || request.Variants is null
            || request.Variants.Count is < 2 or > 4
        )
            return BadRequest(
                new ProblemDetails
                {
                    Detail = "Provide an idempotency key and two to four comparison variants.",
                }
            );
        return Accepted(await service.CreateAsync(
            productId, key.Value, request, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));
    }

    [HttpGet("api/products/{productId:guid}/experiments")]
    public Task<ComparisonJob[]> List(Guid productId, CancellationToken ct) =>
        store.ListAsync(productId, ct);
}
