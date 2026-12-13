using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProductHub.Application.Content;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;
using ProductHub.Domain.Knowledge;
using ProductHub.Infrastructure.Persistence;

namespace ProductHub.Infrastructure.Knowledge;

public sealed class DocumentIngestionQueue(
    ProductHubDbContext db,
    DocumentIngestionService ingestion
) : IDocumentIngestionQueue
{
    public async Task<DocumentDto> EnqueueAsync(IngestDocumentCommand command, CancellationToken ct)
    {
        ingestion.Validate(command);
        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, ct))
            throw new NotFoundException("Product was not found.");
        var hash = Convert.ToHexString(SHA256.HashData(command.Content));
        if (
            await db.KnowledgeDocuments.AnyAsync(
                d => d.ProductId == command.ProductId && d.Sha256 == hash,
                ct
            )
        )
            throw new ConflictException(
                "This document is already attached. Retry its failed processing or upload a different revision."
            );
        var document = KnowledgeDocument.Start(
            command.ProductId,
            command.FileName,
            command.ContentType,
            hash
        );
        db.KnowledgeDocuments.Add(document);
        db.DocumentIngestionJobs.Add(new() { DocumentId = document.Id, Content = command.Content });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error)
            when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictException("This document was already queued by another request.");
        }
        return await ingestion.GetAsync(document.Id, ct);
    }

    public async Task<DocumentDto> RetryAsync(Guid productId, Guid documentId, CancellationToken ct)
    {
        var document =
            await db
                .KnowledgeDocuments.Include(d => d.Chunks)
                .SingleOrDefaultAsync(d => d.Id == documentId && d.ProductId == productId, ct)
            ?? throw new NotFoundException("Document was not found.");
        var job = await db.DocumentIngestionJobs.SingleOrDefaultAsync(
            j => j.DocumentId == documentId,
            ct
        );
        if (document.Status != DocumentIngestionStatus.Failed || job?.Content is null)
            throw new ConflictException(
                "This document cannot be retried. Upload it again if its original file is unavailable."
            );
        db.DocumentChunks.RemoveRange(document.Chunks);
        document.Retry();
        job.Status = "Queued";
        job.LeaseToken = null;
        job.LeaseExpiresAt = null;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Document processing changed. Refresh before retrying.");
        }
        return await ingestion.GetAsync(documentId, ct);
    }
}
