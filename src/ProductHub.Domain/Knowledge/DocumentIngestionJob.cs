namespace ProductHub.Domain.Knowledge;

public sealed class DocumentIngestionJob
{
    public Guid DocumentId { get; set; }
    public byte[]? Content { get; set; }
    public string Status { get; set; } = "Queued";
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
}
