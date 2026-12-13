using ProductHub.Domain.Content;

namespace ProductHub.Application.Content;

public sealed record GenerateDraftCommand(
    Guid ProductId,
    string Language,
    string IdempotencyKey,
    string CorrelationId,
    bool UseRag = false,
    int TopK = 5,
    string? Model = null,
    bool IncludeFacts = true,
    string? RetrievalMode = null,
    ProductContentContext? FrozenContext = null,
    IReadOnlyList<ProductHub.Application.Knowledge.KnowledgeSearchResult>? FrozenKnowledge = null,
    GenerationOptions? FrozenOptions = null,
    long? FrozenRetrievalDurationMs = null,
    Guid? ExperimentId = null
);

public sealed record UpdateDraftCommand(
    string Title,
    string ShortDescription,
    string LongDescription,
    IReadOnlyList<string> Highlights,
    int? Version = null,
    string? AuthorId = null
);

public sealed record ContentDraftDto(
    Guid Id,
    Guid ProductId,
    string Language,
    string Title,
    string ShortDescription,
    string LongDescription,
    IReadOnlyList<string> Highlights,
    ContentDraftStatus Status,
    bool IsCurrent,
    DateTimeOffset CreatedAt,
    Guid GenerationId,
    ClaimReviewReport? Review = null,
    int Version = 1,
    Guid? SourceDraftId = null
);

public sealed record AiGenerationMetadataDto(
    Guid Id,
    string Provider,
    string Model,
    string PromptVersion,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    long? DurationMs,
    int? InputTokens,
    int? OutputTokens,
    string Status,
    string? ErrorCode,
    string CorrelationId,
    string GroundingMode,
    int? RequestedTopK,
    string RetrievalStatus,
    long? RetrievalDurationMs,
    int RetrievedChunkCount,
    int RetrievedDocumentCount,
    IReadOnlyList<RetrievalSourceDto> RetrievalSources,
    string? RetrievalErrorCode,
    bool IncludeFacts,
    string RetrievalMode,
    GenerationParametersDto? Parameters = null
);

public sealed record GenerationParametersDto(
    string SchemaVersion,
    float Temperature,
    long? Seed,
    int MaxOutputTokens
);

public sealed record RetrievalSourceDto(
    Guid DocumentId,
    string FileName,
    string Citation,
    float Score,
    int? GraphHops = null,
    IReadOnlyList<string>? GraphPath = null,
    string? DocumentRevision = null,
    string? ChunkRevision = null,
    string? RetrievalVersion = null,
    int DenseCandidateCount = 0,
    int LexicalCandidateCount = 0,
    string? GraphRevision = null,
    bool? GraphCacheHit = null,
    IReadOnlyList<string>? GraphConcepts = null
);

public sealed class NotFoundException(string message) : Exception(message);

public sealed class GenerationUnavailableException(
    string errorCode,
    string message,
    Exception? innerException = null
) : Exception(message, innerException)
{
    public string ErrorCode { get; } = errorCode;
}
