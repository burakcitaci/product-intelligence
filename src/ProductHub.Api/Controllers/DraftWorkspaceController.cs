using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Application.Products;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Api.Controllers;

[ApiController, Authorize(Roles = "Admin")]
public sealed class DraftWorkspaceController(ProductHubDbContext db) : ControllerBase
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
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
            return NotFound();
        var query = db.ContentDrafts.AsNoTracking().Where(d => d.ProductId == productId);
        var total = await query.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var rows = await query
            .OrderByDescending(d => d.CreatedAt)
            .ThenBy(d => d.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new
            {
                d.Id,
                d.ProductId,
                d.Language,
                d.Title,
                d.ShortDescription,
                d.LongDescription,
                d.Highlights,
                d.Status,
                d.IsCurrent,
                d.CreatedAt,
                d.GenerationId,
                d.ClaimReviewJson,
                d.Version,
                d.SourceDraftId,
            })
            .ToArrayAsync(ct);
        var items = rows.Select(d => new ContentDraftDto(
                d.Id,
                d.ProductId,
                d.Language,
                d.Title,
                d.ShortDescription,
                d.LongDescription,
                d.Highlights,
                d.Status,
                d.IsCurrent,
                d.CreatedAt,
                d.GenerationId,
                d.ClaimReviewJson is null
                    ? null
                    : JsonSerializer.Deserialize<ClaimReviewReport>(d.ClaimReviewJson),
                d.Version,
                d.SourceDraftId
            ))
            .ToArray();
        if (draftId.HasValue && !items.Any(d => d.Id == draftId.Value))
        {
            var selected = await db
                .ContentDrafts.AsNoTracking()
                .SingleOrDefaultAsync(d => d.Id == draftId.Value && d.ProductId == productId, ct);
            if (selected is not null)
                items = [.. items, ContentGenerationService.Map(selected)];
        }
        var ids = items.Select(d => d.GenerationId).Distinct().ToArray();
        var generations = await db
            .AiGenerations.AsNoTracking()
            .Where(g => ids.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, ct);
        return Ok(
            new
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                TotalCount = total,
                TotalPages = (int)Math.Ceiling(total / (double)pageSize),
                Generations = items
                    .Where(d => generations.ContainsKey(d.GenerationId))
                    .ToDictionary(
                        d => d.Id,
                        d => GenerationMetadataMapper.Map(generations[d.GenerationId])
                    ),
            }
        );
    }
}
