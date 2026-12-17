using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductHub.Application.Content;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Route("api/generation/readiness")]
public sealed class GenerationReadinessController(IGenerationReadinessProbe probe) : ControllerBase
{
    [HttpGet]
    public Task<GenerationReadiness> Get(CancellationToken ct) => probe.CheckAsync(ct);
}
