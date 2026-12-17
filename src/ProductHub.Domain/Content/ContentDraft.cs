namespace ProductHub.Domain.Content;

public enum ContentDraftStatus
{
    PendingReview,
    Approved,
    Rejected,
}

public sealed class ContentDraft
{
    private ContentDraft() { }

    private ContentDraft(
        Guid id,
        Guid productId,
        string language,
        string title,
        string shortDescription,
        string longDescription,
        IReadOnlyCollection<string> highlights,
        Guid generationId,
        DateTimeOffset createdAt
    )
    {
        Id = id;
        ProductId = productId;
        Language = Required(language, nameof(language), 10);
        Title = Required(title, nameof(title), 200);
        ShortDescription = Required(shortDescription, nameof(shortDescription), 500);
        LongDescription = Required(longDescription, nameof(longDescription), 8000);
        _highlights = highlights.Select(x => Required(x, nameof(highlights), 300)).ToList();
        if (Highlights.Count > 5)
            throw new ArgumentException("At most five highlights are allowed.", nameof(highlights));
        GenerationId = generationId;
        CreatedAt = createdAt;
        Status = ContentDraftStatus.PendingReview;
    }

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public string Language { get; private set; } = null!;
    public string Title { get; private set; } = null!;
    public string ShortDescription { get; private set; } = null!;
    public string LongDescription { get; private set; } = null!;
    private List<string> _highlights = [];
    public IReadOnlyList<string> Highlights => _highlights.AsReadOnly();
    public ContentDraftStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid GenerationId { get; private set; }
    public Guid? SourceDraftId { get; private set; }
    public int Version { get; private set; } = 1;
    private List<ContentDraftRevision> _revisions = [];
    public IReadOnlyList<ContentDraftRevision> Revisions => _revisions.AsReadOnly();
    public string? ClaimReviewJson { get; private set; }

    public void RecordClaimReview(string json) => ClaimReviewJson = json;

    public bool IsCurrent { get; private set; }

    public static ContentDraft Create(
        Guid productId,
        string language,
        string title,
        string shortDescription,
        string longDescription,
        IEnumerable<string> highlights,
        Guid generationId,
        DateTimeOffset? now = null
    ) =>
        new(
            Guid.NewGuid(),
            productId,
            language,
            title,
            shortDescription,
            longDescription,
            highlights.ToArray(),
            generationId,
            now ?? DateTimeOffset.UtcNow
        );

    public void Approve()
    {
        if (Status != ContentDraftStatus.PendingReview)
            throw new InvalidOperationException("Only pending drafts can be approved.");
        Status = ContentDraftStatus.Approved;
        Version++;
    }

    public void UpdateContent(
        string title,
        string shortDescription,
        string longDescription,
        IEnumerable<string> highlights
    )
    {
        if (Status != ContentDraftStatus.PendingReview)
            throw new InvalidOperationException("Only pending drafts can be edited.");
        EnsureHistory();
        var materialized = highlights.Select(x => Required(x, nameof(highlights), 300)).ToList();
        if (materialized.Count > 5)
            throw new ArgumentException("At most five highlights are allowed.", nameof(highlights));
        Title = Required(title, nameof(title), 200);
        ShortDescription = Required(shortDescription, nameof(shortDescription), 500);
        LongDescription = Required(longDescription, nameof(longDescription), 8000);
        _highlights = materialized;
        Version++;
    }

    public void Reject()
    {
        if (Status is not (ContentDraftStatus.PendingReview or ContentDraftStatus.Approved))
            throw new InvalidOperationException("Only pending or approved drafts can be rejected.");
        Status = ContentDraftStatus.Rejected;
        IsCurrent = false;
        Version++;
    }

    public void MarkCurrent()
    {
        if (Status != ContentDraftStatus.Approved)
            throw new InvalidOperationException("Only approved drafts can be current.");
        IsCurrent = true;
        Version++;
    }

    public void UnmarkCurrent()
    {
        IsCurrent = false;
        Version++;
    }

    public void RecordRevision(string origin, string? authorId)
    {
        _revisions.Add(
            new(
                Version,
                DateTimeOffset.UtcNow,
                origin,
                authorId,
                Title,
                ShortDescription,
                LongDescription,
                Highlights.ToArray()
            )
        );
    }

    public void SetSourceDraft(Guid draftId) => SourceDraftId = draftId;

    private void EnsureHistory()
    {
        if (Revisions.Count == 0)
            _revisions.Add(
                new(
                    Version,
                    CreatedAt,
                    "Legacy",
                    null,
                    Title,
                    ShortDescription,
                    LongDescription,
                    Highlights.ToArray()
                )
            );
    }

    private static string Required(string value, string parameter, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        value = value.Trim();
        if (value.Length > maxLength)
            throw new ArgumentOutOfRangeException(parameter, $"Maximum length is {maxLength}.");
        return value;
    }
}

public sealed record ContentDraftRevision(
    int Version,
    DateTimeOffset SavedAt,
    string Origin,
    string? AuthorId,
    string Title,
    string ShortDescription,
    string LongDescription,
    IReadOnlyList<string> Highlights
)
{
    public IReadOnlyList<string> Highlights { get; } = Array.AsReadOnly(Highlights.ToArray());
}
