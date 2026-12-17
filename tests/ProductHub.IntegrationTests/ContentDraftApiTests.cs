using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ProductHub.Application.Abstractions;
using ProductHub.Application.Content;
using ProductHub.Application.Knowledge;
using ProductHub.Application.Products;
using ProductHub.Domain.Agents;
using ProductHub.Domain.Content;
using ProductHub.Domain.Knowledge;
using ProductHub.Domain.Users;
using ProductHub.Infrastructure.Persistence;
using ProductHub.Infrastructure.Security;

namespace ProductHub.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ContentDraftApiTests(SqlServerFixture database)
{
    [Fact]
    public async Task GenerateThenRead_PersistsDraftWithoutOllama()
    {
        var fake = new FakeContentGenerator();
        await using var factory = CreateFactory(fake);
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"AI-{Guid.NewGuid():N}",
                name = "Trail Bottle",
                brand = "Northwind",
                attributes = new[]
                {
                    new
                    {
                        name = "Volume",
                        value = "750",
                        unit = "ml",
                    },
                },
            }
        );
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();

        var idempotencyKey = $"test-{Guid.NewGuid():N}";
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product!.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(new { language = "de" }),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = await response.Content.ReadFromJsonAsync<ContentDraftDto>();
        Assert.NotNull(draft);
        Assert.Equal("de", draft.Language);
        Assert.Equal("Faktischer Titel", draft.Title);
        Assert.Equal(1, fake.CallCount);

        using var replayRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(new { language = "de" }),
        };
        replayRequest.Headers.Add("Idempotency-Key", idempotencyKey);
        var replay = await (
            await client.SendAsync(replayRequest)
        ).Content.ReadFromJsonAsync<ContentDraftDto>();
        Assert.Equal(draft.Id, replay!.Id);
        Assert.Equal(1, fake.CallCount);

        var stored = await client.GetFromJsonAsync<ContentDraftDto>($"/api/drafts/{draft.Id}");
        Assert.Equal(draft.Id, stored!.Id);
        var list = await client.GetFromJsonAsync<List<ContentDraftDto>>(
            $"/api/products/{product.Id}/drafts"
        );
        Assert.Contains(list!, x => x.Id == draft.Id);
    }

    [Fact]
    public async Task Generate_WithoutIdempotencyKey_ReturnsBadRequest()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"NO-KEY-{Guid.NewGuid():N}",
                name = "Item",
                brand = "Brand",
                attributes = Array.Empty<object>(),
            }
        );
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();
        var response = await client.PostAsJsonAsync(
            $"/api/products/{product!.Id}/drafts/generate",
            new { language = "de" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Review_ApprovesDraftAndExposesGenerationMetadata()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"REVIEW-{Guid.NewGuid():N}",
                name = "Review Item",
                brand = "Northwind",
                attributes = Array.Empty<object>(),
            }
        );
        var product = await productResponse.Content.ReadFromJsonAsync<ProductDto>();
        using var generate = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product!.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(new { language = "en" }),
        };
        generate.Headers.Add("Idempotency-Key", $"review-{Guid.NewGuid():N}");
        var draft = await (
            await client.SendAsync(generate)
        ).Content.ReadFromJsonAsync<ContentDraftDto>();

        var editResponse = await client.PutAsJsonAsync(
            $"/api/drafts/{draft!.Id}",
            new
            {
                title = "Human-edited title",
                shortDescription = "Human-edited short copy",
                longDescription = "Human-edited long copy for the product.",
                highlights = new[] { "Edited fact one", "Edited fact two", "Edited fact three" },
            }
        );
        var edited = await editResponse.Content.ReadFromJsonAsync<ContentDraftDto>();
        Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
        Assert.Equal("Human-edited title", edited!.Title);

        var unacknowledged = await client.PostAsync($"/api/drafts/{draft.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, unacknowledged.StatusCode);
        var approvedResponse = await client.PostAsJsonAsync(
            $"/api/drafts/{draft.Id}/approve",
            new { acknowledgeWarnings = true }
        );
        var approved = await approvedResponse.Content.ReadFromJsonAsync<ContentDraftDto>();
        Assert.Equal(HttpStatusCode.OK, approvedResponse.StatusCode);
        Assert.Equal(ContentDraftStatus.Approved, approved!.Status);
        Assert.True(approved.Review!.WarningsAcknowledged);
        Assert.NotNull(approved.Review.AcknowledgedBy);
        Assert.NotNull(approved.Review.AcknowledgedAt);
        var reloaded = await client.GetFromJsonAsync<ContentDraftDto>($"/api/drafts/{draft.Id}");
        Assert.True(reloaded!.Review!.WarningsAcknowledged);
        Assert.Equal(edited.Review!.Context.Sku, reloaded.Review.Context.Sku);
        Assert.Equal(edited.Review.Context.Name, reloaded.Review.Context.Name);

        var editAfterApproval = await client.PutAsJsonAsync(
            $"/api/drafts/{draft.Id}",
            new
            {
                title = "Too late",
                shortDescription = "Short",
                longDescription = "Long",
                highlights = new[] { "One", "Two", "Three" },
            }
        );
        Assert.Equal(HttpStatusCode.Conflict, editAfterApproval.StatusCode);

        var rejectedAfterApproval = await client.PostAsync($"/api/drafts/{draft.Id}/reject", null);
        Assert.Equal(HttpStatusCode.OK, rejectedAfterApproval.StatusCode);
        var rejected = await rejectedAfterApproval.Content.ReadFromJsonAsync<ContentDraftDto>();
        Assert.Equal(ContentDraftStatus.Rejected, rejected!.Status);
        Assert.False(rejected.IsCurrent);

        var metadata = await client.GetFromJsonAsync<AiGenerationMetadataDto>(
            $"/api/drafts/{draft.Id}/generation"
        );
        Assert.Equal("Ollama", metadata!.Provider);
        Assert.Equal(draft.GenerationId, metadata.Id);
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "None")]
    [InlineData(true, "Naive")]
    [InlineData(false, "Naive")]
    [InlineData(true, "Advanced")]
    [InlineData(false, "Advanced")]
    [InlineData(true, "Graph")]
    [InlineData(false, "Graph")]
    public async Task Generate_SelectedGroundingOptionsRoundTripThroughDatabase(
        bool includeFacts,
        string mode
    )
    {
        var generator = new FakeContentGenerator();
        var vectors = new FakeVectors();
        await using var factory = CreateFactory(generator, vectors);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"RAG-{Guid.NewGuid():N}",
                name = "Bottle",
                brand = "Acme",
                attributes = new[]
                {
                    new
                    {
                        name = "Capacity",
                        value = "750",
                        unit = "ml",
                    },
                },
            }
        );
        var product = (await response.Content.ReadFromJsonAsync<ProductDto>())!;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            Assert.False(db.Database.HasPendingModelChanges());
            var document = KnowledgeDocument.Start(
                product.Id,
                "manual.md",
                "text/plain",
                Guid.NewGuid().ToString("N")
            );
            document.Complete(["Clean the bottle with warm water."]);
            db.KnowledgeDocuments.Add(document);
            await db.SaveChangesAsync();
            vectors.Hits = [new(document.Chunks.Single().Id, .9f)];
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(
                new
                {
                    language = "en",
                    includeFacts,
                    retrievalMode = mode,
                    topK = 3,
                }
            ),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var generated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, generated.StatusCode);
        Assert.NotNull(generated.Headers.Location);
        var draft = (await generated.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        var metadata = (
            await client.GetFromJsonAsync<AiGenerationMetadataDto>(
                $"/api/drafts/{draft.Id}/generation"
            )
        )!;
        Assert.Equal(includeFacts, metadata.IncludeFacts);
        Assert.Equal(mode, metadata.RetrievalMode);
        Assert.NotNull(metadata.Parameters);
        Assert.Equal(GeneratedContentContract.Version, metadata.Parameters.SchemaVersion);
        Assert.Equal(0, metadata.Parameters.Temperature);
        Assert.Equal(42, metadata.Parameters.Seed);
        Assert.Equal(2048, metadata.Parameters.MaxOutputTokens);
        Assert.Equal(mode == "None" ? "NotRequested" : "Succeeded", metadata.RetrievalStatus);
        Assert.Equal(mode == "None" ? null : (int?)3, metadata.RequestedTopK);
        Assert.Equal(includeFacts ? 1 : 0, generator.LastContext!.Attributes.Count);
        Assert.Equal(mode == "None" ? 0 : 1, generator.LastContext.Grounding.Count);
        if (mode == "Graph")
        {
            var source = Assert.Single(metadata.RetrievalSources);
            Assert.Equal(0, source.GraphHops);
            Assert.Equal(new[] { "manual.md#chunk-0" }, source.GraphPath);
        }
    }

    [Fact]
    public async Task Generate_GraphRagPersistsTwoHopSourcesMissingFromVectorResults()
    {
        var generator = new FakeContentGenerator();
        var vectors = new FakeVectors();
        await using var factory = CreateFactory(generator, vectors);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"GRAPH-{Guid.NewGuid():N}",
                name = "Kettle",
                brand = "Acme",
                attributes = Array.Empty<object>(),
            }
        );
        var product = (await response.Content.ReadFromJsonAsync<ProductDto>())!;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            var root = KnowledgeDocument.Start(
                product.Id,
                "control.md",
                "text/plain",
                Guid.NewGuid().ToString("N")
            );
            root.Complete(["Thermostat controls kettle temperature."]);
            var bridge = KnowledgeDocument.Start(
                product.Id,
                "care.md",
                "text/plain",
                Guid.NewGuid().ToString("N")
            );
            bridge.Complete(["Thermostat needs regular descaling."]);
            var leaf = KnowledgeDocument.Start(
                product.Id,
                "cleaning.md",
                "text/plain",
                Guid.NewGuid().ToString("N")
            );
            leaf.Complete(["Descaling removes mineral residue."]);
            db.KnowledgeDocuments.AddRange(root, bridge, leaf);
            await db.SaveChangesAsync();
            vectors.Hits = [new(root.Chunks.Single().Id, .9f)];
        }
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(
                new
                {
                    language = "en",
                    includeFacts = false,
                    retrievalMode = "Graph",
                    topK = 3,
                }
            ),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var generated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, generated.StatusCode);
        var draft = (await generated.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        var metadata = (
            await client.GetFromJsonAsync<AiGenerationMetadataDto>(
                $"/api/drafts/{draft.Id}/generation"
            )
        )!;
        Assert.Equal("GraphRag", metadata.GroundingMode);
        Assert.Equal("Graph", metadata.RetrievalMode);
        Assert.False(metadata.IncludeFacts);
        Assert.Equal(3, metadata.RetrievedDocumentCount);
        var source = Assert.Single(metadata.RetrievalSources, x => x.FileName == "cleaning.md");
        Assert.Equal(2, source.GraphHops);
        Assert.Equal(
            new[]
            {
                "control.md#chunk-0",
                "shared-concept:thermostat",
                "care.md#chunk-0",
                "shared-concept:descaling",
                "cleaning.md#chunk-0",
            },
            source.GraphPath
        );
        Assert.Empty(generator.LastContext!.Attributes);
        Assert.Contains(generator.LastContext.Grounding, x => x.Citation == "cleaning.md#chunk-0");
    }

    [Fact]
    public async Task Generate_InvalidRetrievalModeReturnsValidationProblem()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{Guid.NewGuid()}/drafts/generate"
        )
        {
            Content = JsonContent.Create(new { retrievalMode = "Unknown" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("retrievalMode", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SqlLexicalSearch_RecoversIndependentCandidatesAndPersistsRevisions()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"LX-{Guid.NewGuid():N}",
                name = "AX-900",
                brand = "Test",
            }
        );
        var product = (await response.Content.ReadFromJsonAsync<ProductDto>())!;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            var doc = KnowledgeDocument.Start(product.Id, "exact.md", "text/plain", "file-sha-v1");
            doc.Complete(["AX-900 cleaning instructions. Never immerse the controls."]);
            db.KnowledgeDocuments.Add(doc);
            await db.SaveChangesAsync();
        }
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/drafts/generate"
        )
        {
            Content = JsonContent.Create(new { language = "en", retrievalMode = "Advanced" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var generated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, generated.StatusCode);
        var draft = (await generated.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        var audit = (
            await client.GetFromJsonAsync<AiGenerationMetadataDto>(
                $"/api/drafts/{draft.Id}/generation"
            )
        )!;
        var source = Assert.Single(audit.RetrievalSources);
        Assert.Equal(0, source.DenseCandidateCount);
        Assert.Equal(1, source.LexicalCandidateCount);
        Assert.Equal("file-sha-v1", source.DocumentRevision);
        Assert.Equal(64, source.ChunkRevision!.Length);
        Assert.Equal(source.ChunkRevision, draft.Review!.Context.Grounding.Single().ChunkRevision);
    }

    [Fact]
    public async Task Jobs_DuplicateKeySurvivesReconnectAndCancelledQueueMakesNoModelCall()
    {
        var fake = new FakeContentGenerator();
        await using var factory = CreateFactory(fake);
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"JB-{Guid.NewGuid():N}",
                name = "Bottle",
                brand = "Test",
            }
        );
        var product = (await productResponse.Content.ReadFromJsonAsync<ProductDto>())!;
        var key = Guid.NewGuid().ToString();
        async Task<GenerationJobDto> Enqueue()
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/products/{product.Id}/generation-jobs"
            )
            {
                Content = JsonContent.Create(new { language = "en" }),
            };
            request.Headers.Add("Idempotency-Key", key);
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<GenerationJobDto>())!;
        }
        var first = await Enqueue();
        Assert.Equal(first.Id, (await Enqueue()).Id);
        var reconnect = await client.GetFromJsonAsync<GenerationJobDto[]>(
            $"/api/products/{product.Id}/generation-jobs"
        );
        Assert.Equal(first.Id, Assert.Single(reconnect!).Id);
        var cancelled = await client.PostAsync($"/api/generation-jobs/{first.Id}/cancel", null);
        Assert.Equal(
            "Cancelled",
            (await cancelled.Content.ReadFromJsonAsync<GenerationJobDto>())!.Status
        );
        Assert.Equal(0, fake.CallCount);
    }

    [Fact]
    public async Task Jobs_WorkerSavesDraftAndRecoveryDoesNotRepeatAmbiguousModelCall()
    {
        var fake = new FakeContentGenerator();
        await using var factory = CreateFactory(fake);
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"WK-{Guid.NewGuid():N}",
                name = "Bottle",
                brand = "Test",
            }
        );
        var product = (await productResponse.Content.ReadFromJsonAsync<ProductDto>())!;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/generation-jobs"
        )
        {
            Content = JsonContent.Create(new { language = "en" }),
        };
        var key = Guid.NewGuid().ToString();
        request.Headers.Add("Idempotency-Key", key);
        var queued = (
            await (await client.SendAsync(request)).Content.ReadFromJsonAsync<GenerationJobDto>()
        )!;
        var worker = new ProductHub.Api.Services.GenerationJobWorker(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft
                .Extensions
                .Logging
                .Abstractions
                .NullLogger<ProductHub.Api.Services.GenerationJobWorker>
                .Instance
        );
        Assert.True(await worker.RunNextAsync(default));
        var ready = (
            await client.GetFromJsonAsync<GenerationJobDto>($"/api/generation-jobs/{queued.Id}")
        )!;
        Assert.Equal("Succeeded", ready.Status);
        Assert.Equal("Ready", ready.Stage);
        Assert.NotNull(ready.DraftId);
        Assert.Equal(1, fake.CallCount);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            await db
                .GenerationJobs.Where(j => j.Id == queued.Id)
                .ExecuteUpdateAsync(s =>
                    s.SetProperty(j => j.Status, "Running")
                        .SetProperty(j => j.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-5))
                        .SetProperty(j => j.LeaseToken, Guid.NewGuid())
                );
        }
        await worker.RecoverAsync(default);
        Assert.Equal(
            "Succeeded",
            (
                await client.GetFromJsonAsync<GenerationJobDto>($"/api/generation-jobs/{queued.Id}")
            )!.Status
        );
        Assert.Equal(1, fake.CallCount);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            await db.ContentDrafts.Where(d => d.Id == ready.DraftId).ExecuteDeleteAsync();
            await db
                .GenerationJobs.Where(j => j.Id == queued.Id)
                .ExecuteUpdateAsync(s =>
                    s.SetProperty(j => j.Status, "Running")
                        .SetProperty(j => j.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-5))
                        .SetProperty(j => j.LeaseToken, Guid.NewGuid())
                        .SetProperty(j => j.DraftId, (Guid?)null)
                );
        }
        await worker.RecoverAsync(default);
        var interrupted = (
            await client.GetFromJsonAsync<GenerationJobDto>($"/api/generation-jobs/{queued.Id}")
        )!;
        Assert.Equal("Failed", interrupted.Status);
        Assert.Equal("interrupted", interrupted.ErrorCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task Jobs_RunningCancellationReachesTheModelAndPersistsTerminalState()
    {
        var fake = new WaitingContentGenerator();
        await using var factory = CreateFactory(fake);
        using var client = factory.CreateClient();
        var productResponse = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"CN-{Guid.NewGuid():N}",
                name = "Bottle",
                brand = "Test",
            }
        );
        var product = (await productResponse.Content.ReadFromJsonAsync<ProductDto>())!;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/products/{product.Id}/generation-jobs"
        )
        {
            Content = JsonContent.Create(new { language = "en" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var queued = (
            await (await client.SendAsync(request)).Content.ReadFromJsonAsync<GenerationJobDto>()
        )!;
        var worker = new ProductHub.Api.Services.GenerationJobWorker(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft
                .Extensions
                .Logging
                .Abstractions
                .NullLogger<ProductHub.Api.Services.GenerationJobWorker>
                .Instance
        );
        var running = worker.RunNextAsync(default);
        await fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var cancelling = await client.PostAsync($"/api/generation-jobs/{queued.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelling.StatusCode);
        await running.WaitAsync(TimeSpan.FromSeconds(15));
        var cancelled = (
            await client.GetFromJsonAsync<GenerationJobDto>($"/api/generation-jobs/{queued.Id}")
        )!;
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Null(cancelled.DraftId);
    }

    private sealed class WaitingContentGenerator : IContentGenerator
    {
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<GeneratedProductContent> GenerateAsync(
            ProductContentContext context,
            GenerationOptions options,
            CancellationToken ct
        )
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Cancellation should interrupt generation.");
        }
    }

    [Fact]
    public async Task Audit_IncludesFailuresCancelledJobsAndSuccessWithoutDuplicatingJobGenerations()
    {
        var errorText = "Ollama could not complete the generation request.";
        await using var factory = CreateFactory(
            new FakeContentGenerator
            {
                Error = new ContentGenerationException("generation-failed", errorText),
            }
        );
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/products",
            new
            {
                sku = $"AUD-{Guid.NewGuid():N}",
                name = "Audit product",
                brand = "Test",
            }
        );
        var product = (await response.Content.ReadFromJsonAsync<ProductDto>())!;
        using (
            var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/products/{product.Id}/drafts/generate"
            )
            {
                Content = JsonContent.Create(new { language = "de", includeFacts = false }),
            }
        )
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            Assert.Equal(
                HttpStatusCode.ServiceUnavailable,
                (await client.SendAsync(request)).StatusCode
            );
        }
        async Task<GenerationJobDto> Enqueue(string language, string mode, bool facts)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/products/{product.Id}/generation-jobs"
            )
            {
                Content = JsonContent.Create(
                    new
                    {
                        language,
                        retrievalMode = mode,
                        includeFacts = facts,
                        topK = 3,
                        model = "llama3.1:8b",
                    }
                ),
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var queued = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
            return (await queued.Content.ReadFromJsonAsync<GenerationJobDto>())!;
        }
        var failedJob = await Enqueue("en", "None", true);
        var worker = new ProductHub.Api.Services.GenerationJobWorker(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft
                .Extensions
                .Logging
                .Abstractions
                .NullLogger<ProductHub.Api.Services.GenerationJobWorker>
                .Instance
        );
        await worker.RunNextAsync(default);
        var cancelled = await Enqueue("de", " advanced ", false);
        await client.PostAsync($"/api/generation-jobs/{cancelled.Id}/cancel", null);
        Guid successId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
            var generation = AiGeneration.Start(
                product.Id,
                Guid.NewGuid().ToString(),
                "Test",
                "qwen3:8b",
                "test",
                "en",
                GroundingMode.GraphRag,
                "audit-test",
                2
            );
            generation.Complete(12, 24);
            var draft = ContentDraft.Create(
                product.Id,
                "en",
                "Success",
                "Short",
                "Long",
                [],
                generation.Id
            );
            db.AiGenerations.Add(generation);
            db.ContentDrafts.Add(draft);
            successId = draft.Id;
            var outsider = ProductHub.Domain.Products.Product.Create(
                $"OTHER-{Guid.NewGuid():N}",
                "Other",
                "Test"
            );
            db.Products.Add(outsider);
            var privateGeneration = AiGeneration.Start(
                outsider.Id,
                "other-key",
                "Test",
                "private",
                "test",
                "de",
                GroundingMode.FactsOnly,
                "other-trace"
            );
            privateGeneration.Fail("timeout");
            db.AiGenerations.Add(privateGeneration);
            await db.SaveChangesAsync();
        }
        var all = (
            await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
                $"/api/products/{product.Id}/generations"
            )
        )!;
        Assert.Equal(4, all.TotalCount);
        Assert.Equal(4, all.Items.Count);
        var failed = Assert.Single(all.Items, entry => entry.JobId == failedJob.Id);
        Assert.Equal("Failed", failed.Status);
        Assert.Equal(errorText, failed.ErrorMessage);
        Assert.NotNull(failed.GenerationId);
        Assert.Null(failed.DraftId);
        Assert.NotNull(failed.Metadata);
        Assert.Equal("llama3.1:8b", failed.Model);
        Assert.Equal("en", failed.Language);
        Assert.True(failed.IncludeFacts);
        var beforeInference = Assert.Single(all.Items, entry => entry.JobId == cancelled.Id);
        Assert.Equal("Cancelled", beforeInference.Status);
        Assert.Null(beforeInference.GenerationId);
        Assert.Null(beforeInference.Metadata);
        Assert.Equal("Advanced", beforeInference.RetrievalMode);
        Assert.False(beforeInference.IncludeFacts);
        Assert.Equal(3, beforeInference.RequestedTopK);
        Assert.Equal(
            successId,
            Assert.Single(all.Items, entry => entry.Status == "Succeeded").DraftId
        );
        var synchronous = Assert.Single(
            all.Items,
            entry => entry.Status == "Failed" && entry.JobId is null
        );
        Assert.Equal(errorText, synchronous.ErrorMessage);
        Assert.False(synchronous.IncludeFacts);
        var failedOnly = (
            await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
                $"/api/products/{product.Id}/generations?status=failed"
            )
        )!;
        Assert.Equal(2, failedOnly.TotalCount);
        Assert.All(failedOnly.Items, entry => Assert.Equal("Failed", entry.Status));
        var english = (
            await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
                $"/api/products/{product.Id}/generations?language=en"
            )
        )!;
        Assert.Equal(2, english.TotalCount);
        Assert.All(english.Items, entry => Assert.Equal("en", entry.Language));
        var first = (
            await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
                $"/api/products/{product.Id}/generations?pageSize=2"
            )
        )!;
        var second = (
            await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
                $"/api/products/{product.Id}/generations?pageSize=2&page=2"
            )
        )!;
        Assert.Equal(
            4,
            first.Items.Concat(second.Items).Select(entry => entry.Id).Distinct().Count()
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.GetAsync($"/api/products/{product.Id}/generations?status=invalid")
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/products/{Guid.NewGuid()}/generations")).StatusCode
        );
    }

    [Fact]
    public async Task PublishingConflict_RollsBackPreviousPublishedVersion()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        var (product, previous, replacement) = await SeedPublicationAsync(factory);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var stale = await db.ContentDrafts.SingleAsync(d => d.Id == replacement.Id);
        using (var other = factory.Services.CreateScope())
            await other
                .ServiceProvider.GetRequiredService<ProductHubDbContext>()
                .ContentDrafts.Where(d => d.Id == replacement.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Version, d => d.Version + 1));
        var service = scope.ServiceProvider.GetRequiredService<DraftCommands>();
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SetCurrentAsync(stale.Id, default, stale.Version)
        );
        using var check = factory.Services.CreateScope();
        var published = await check
            .ServiceProvider.GetRequiredService<ProductHubDbContext>()
            .ContentDrafts.Where(d => d.ProductId == product.Id && d.IsCurrent)
            .Select(d => d.Id)
            .ToArrayAsync();
        Assert.Equal([previous.Id], published);
    }

    [Fact]
    public async Task DraftCopy_HistoryWorkspaceAndStaleReviewRemainConsistent()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        var (product, previous, replacement) = await SeedPublicationAsync(factory);
        using var client = factory.CreateClient();
        var copiedResponse = await client.PostAsJsonAsync(
            $"/api/drafts/{replacement.Id}/copy",
            new { }
        );
        copiedResponse.EnsureSuccessStatusCode();
        var copy = (await copiedResponse.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        var edit = await client.PutAsJsonAsync(
            $"/api/drafts/{copy.Id}",
            new
            {
                title = "Manual revision",
                copy.ShortDescription,
                copy.LongDescription,
                copy.Highlights,
                copy.Version,
            }
        );
        edit.EnsureSuccessStatusCode();
        var updated = (await edit.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        var stale = await client.PostAsJsonAsync(
            $"/api/drafts/{copy.Id}/approve",
            new { copy.Version }
        );
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var revisions = (
            await client.GetFromJsonAsync<ContentDraftRevision[]>(
                $"/api/drafts/{copy.Id}/revisions"
            )
        )!;
        Assert.Equal(2, revisions.Length);
        Assert.Contains(revisions, r => r.Title == replacement.Title);
        var restoredResponse = await client.PostAsJsonAsync(
            $"/api/drafts/{copy.Id}/copy",
            new { revision = revisions.Min(r => r.Version) }
        );
        restoredResponse.EnsureSuccessStatusCode();
        var restored = (await restoredResponse.Content.ReadFromJsonAsync<ContentDraftDto>())!;
        Assert.Equal(replacement.Title, restored.Title);
        Assert.Equal(ContentDraftStatus.PendingReview, restored.Status);
        Assert.False(restored.IsCurrent);
        var workspace = await client.GetAsync(
            $"/api/products/{product.Id}/draft-workspace?pageSize=2"
        );
        workspace.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(
            await workspace.Content.ReadAsStringAsync()
        );
        Assert.Equal(4, json.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("items").GetArrayLength());
        var audit = await client.GetFromJsonAsync<PagedResult<GenerationAuditEntryDto>>(
            $"/api/products/{product.Id}/generations"
        );
        Assert.Equal(2, audit!.TotalCount);
    }

    private async Task<(
        ProductHub.Domain.Products.Product Product,
        ContentDraft Previous,
        ContentDraft Replacement
    )> SeedPublicationAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var product = ProductHub.Domain.Products.Product.Create(
            $"PUB-{Guid.NewGuid():N}",
            "Publication test",
            "Acme"
        );
        var previousGeneration = AiGeneration.Start(
            product.Id,
            Guid.NewGuid().ToString(),
            "Ollama",
            "qwen3:8b",
            "product-description-v4",
            "de",
            GroundingMode.FactsOnly,
            "test"
        );
        var nextGeneration = AiGeneration.Start(
            product.Id,
            Guid.NewGuid().ToString(),
            "Ollama",
            "qwen3:8b",
            "product-description-v4",
            "de",
            GroundingMode.FactsOnly,
            "test"
        );
        previousGeneration.Complete(1, 1);
        nextGeneration.Complete(1, 1);
        var previous = ContentDraft.Create(
            product.Id,
            "de",
            "Published",
            "Short",
            "Long",
            [],
            previousGeneration.Id
        );
        var replacement = ContentDraft.Create(
            product.Id,
            "de",
            "Replacement",
            "Short",
            "Long",
            [],
            nextGeneration.Id
        );
        previous.RecordRevision("AI", null);
        replacement.RecordRevision("AI", null);
        previous.Approve();
        previous.MarkCurrent();
        replacement.Approve();
        db.Products.Add(product);
        db.AiGenerations.AddRange(previousGeneration, nextGeneration);
        db.ContentDrafts.AddRange(previous, replacement);
        await db.SaveChangesAsync();
        return (product, previous, replacement);
    }

    [Fact]
    public async Task QueuedDocument_FailedIndexCanRetryAndReleasesUploadedBytesOnSuccess()
    {
        var vectors = new FakeVectors { FailNextUpsert = true };
        await using var factory = CreateFactory(new FakeContentGenerator(), vectors);
        var (product, _, _) = await SeedPublicationAsync(factory);
        using var client = factory.CreateClient();
        using var upload = new MultipartFormDataContent();
        var file = new ByteArrayContent(
            System.Text.Encoding.UTF8.GetBytes("Bottle storage instructions. Keep the bottle dry.")
        );
        file.Headers.ContentType = new("text/plain");
        upload.Add(file, "file", "guide.txt");
        upload.Add(new StringContent(product.Id.ToString()), "productId");
        var queued = await client.PostAsync("/api/document-jobs", upload);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        var document = (await queued.Content.ReadFromJsonAsync<DocumentDto>())!;
        var worker =
            ActivatorUtilities.CreateInstance<ProductHub.Api.Services.DocumentIngestionWorker>(
                factory.Services
            );
        Assert.True(await worker.RunNextAsync(default));
        var failed = (await client.GetFromJsonAsync<DocumentDto>($"/api/documents/{document.Id}"))!;
        Assert.Equal(DocumentIngestionStatus.Failed, failed.Status);
        var retry = await client.PostAsync(
            $"/api/products/{product.Id}/documents/{document.Id}/retry",
            null
        );
        retry.EnsureSuccessStatusCode();
        Assert.True(await worker.RunNextAsync(default));
        var ready = (await client.GetFromJsonAsync<DocumentDto>($"/api/documents/{document.Id}"))!;
        Assert.Equal(DocumentIngestionStatus.Completed, ready.Status);
        Assert.Equal("Ready", ready.ProcessingStage);
        using var scope = factory.Services.CreateScope();
        var job = await scope
            .ServiceProvider.GetRequiredService<ProductHubDbContext>()
            .DocumentIngestionJobs.SingleAsync(j => j.DocumentId == document.Id);
        Assert.Equal("Succeeded", job.Status);
        Assert.Null(job.Content);
    }

    [Fact]
    public async Task Comparison_CapturesInputsOnceAndReplaysWithoutDuplicateJobs()
    {
        var generator = new FakeContentGenerator();
        await using var factory = CreateFactory(generator);
        var (product, _, _) = await SeedPublicationAsync(factory);
        using var client = factory.CreateClient();
        var key = Guid.NewGuid().ToString();
        var body = new
        {
            language = "de",
            includeFacts = true,
            topK = 5,
            variants = new[]
            {
                new { model = "qwen3:8b", retrievalMode = "None" },
                new { model = "llama3.1:8b", retrievalMode = "None" },
            },
        };
        async Task<ComparisonQueued> SubmitAsync()
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/products/{product.Id}/experiments"
            )
            {
                Content = JsonContent.Create(body),
            };
            request.Headers.Add("Idempotency-Key", key);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<ComparisonQueued>())!;
        }
        var accepted = await Task.WhenAll(SubmitAsync(), SubmitAsync());
        Assert.Equal(2, accepted[0].Jobs.Length);
        Assert.Equal(accepted[0].Jobs, accepted[1].Jobs);
        Assert.Equal(accepted[0].Jobs, (await SubmitAsync()).Jobs);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var commands = await db
            .GenerationJobs.Where(j =>
                j.ProductId == product.Id && j.IdempotencyKey.StartsWith("experiment:")
            )
            .Select(j => j.CommandJson)
            .ToArrayAsync();
        Assert.Equal(2, commands.Length);
        await db
            .Products.Where(p => p.Id == product.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, "Changed after snapshot"));
        foreach (var json in commands)
        {
            var command = System.Text.Json.JsonSerializer.Deserialize<GenerateDraftCommand>(json)!;
            Assert.Equal(product.Name, command.FrozenContext!.Name);
            await scope
                .ServiceProvider.GetRequiredService<ContentGenerationService>()
                .GenerateAsync(command, default);
            Assert.Equal(product.Name, generator.LastContext!.Name);
        }
        await db.GenerationJobs.Where(j => j.ProductId == product.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task SupersededSource_AppearsInImpactAndStaleQueue_AndRegenerationIsIdempotent()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var catalog = ProductHub.Domain.Catalogs.Catalog.Create(
            $"Impact {Guid.NewGuid():N}",
            "Source lifecycle"
        );
        var product = ProductHub.Domain.Products.Product.Create(
            $"SRC-{Guid.NewGuid():N}",
            "Bottle",
            "Acme",
            catalogId: catalog.Id,
            null
        );
        var source = KnowledgeDocument.Start(
            product.Id,
            "old.txt",
            "text/plain",
            Guid.NewGuid().ToString("N")
        );
        var replacement = KnowledgeDocument.Start(
            product.Id,
            "new.txt",
            "text/plain",
            Guid.NewGuid().ToString("N")
        );
        source.Complete(["Bottle source instructions"]);
        replacement.Complete(["Updated bottle instructions"]);
        var generation = AiGeneration.Start(
            product.Id,
            Guid.NewGuid().ToString(),
            "Ollama",
            "qwen3:8b",
            "product-description-v4",
            "de",
            GroundingMode.Rag,
            "test",
            5
        );
        generation.RecordRetrieval(
            1,
            1,
            1,
            System.Text.Json.JsonSerializer.Serialize(
                new[] { new RetrievalSourceDto(source.Id, source.FileName, "old.txt#chunk-0", .9f) }
            )
        );
        generation.Complete(1, 1);
        var draft = ContentDraft.Create(
            product.Id,
            "de",
            "Published source content",
            "Short",
            "Long",
            [],
            generation.Id
        );
        draft.RecordRevision("AI", null);
        draft.Approve();
        draft.MarkCurrent();
        source.SupersedeWith(replacement);
        db.Catalogs.Add(catalog);
        db.Products.Add(product);
        db.KnowledgeDocuments.AddRange(source, replacement);
        db.AiGenerations.Add(generation);
        db.ContentDrafts.Add(draft);
        await db.SaveChangesAsync();
        var queue =
            await client.GetFromJsonAsync<ProductHub.Application.Catalogs.ReviewQueueResult>(
                $"/api/catalogs/{catalog.Id}/review-queue?filter=stale&language=de"
            );
        Assert.Single(queue!.Items);
        Assert.True(queue.Items[0].StaleContent);
        var impact = await client.GetAsync(
            $"/api/products/{product.Id}/documents/{source.Id}/impact"
        );
        impact.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(
            await impact.Content.ReadAsStringAsync()
        );
        Assert.Equal(1, json.RootElement.GetArrayLength());
        var key = Guid.NewGuid().ToString();
        for (var index = 0; index < 2; index++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/products/{product.Id}/documents/{source.Id}/regenerate"
            );
            request.Headers.Add("Idempotency-Key", key);
            Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(request)).StatusCode);
        }
        Assert.Equal(1, await db.GenerationJobs.CountAsync(j => j.ProductId == product.Id));
        await db.GenerationJobs.Where(j => j.ProductId == product.Id).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Login_PreservesCredentialValidationAndCookieLifetime()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        const string password = "test-login-password";
        var email = $"{Guid.NewGuid():N}@example.test";
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        db.AppUsers.Add(AppUser.Create(email, "Test User", PasswordService.Hash(password), AppUserRole.User));
        await db.SaveChangesAsync();
        using var client = factory.CreateClient();
        using var invalid = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "bad" });
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        using var session = await client.PostAsJsonAsync("/api/auth/login",
            new { email = $" {email.ToUpperInvariant()} ", password });
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.DoesNotContain("expires=", Assert.Single(session.Headers.GetValues("Set-Cookie")),
            StringComparison.OrdinalIgnoreCase);
        using var persistent = await client.PostAsJsonAsync("/api/auth/login",
            new { email, password, rememberMe = true });
        Assert.Equal(HttpStatusCode.OK, persistent.StatusCode);
        Assert.Contains("expires=", Assert.Single(persistent.Headers.GetValues("Set-Cookie")),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GenerationFailure_LeavesStagedCancelledDraftUncommitted()
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        var (product, _, _) = await SeedPublicationAsync(factory);
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IContentGenerationStore>();
        var key = Guid.NewGuid().ToString();
        var generation = AiGeneration.Start(
            product.Id, key, "Ollama", "qwen3:8b", "test", "en", GroundingMode.FactsOnly, key);
        await store.AddGenerationAsync(generation, default);
        await store.SaveChangesAsync(default);
        generation.Complete(3, 5);
        var draft = ContentDraft.Create(product.Id, "en", "Draft", "Short", "Long", [], generation.Id);
        await store.AddDraftAsync(draft, default);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveChangesAsync(cancel.Token));
        await store.RecordFailureAsync(generation, "cancelled", default);
        await store.SaveChangesAsync(default);

        using var check = factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var saved = await db.AiGenerations.SingleAsync(g => g.Id == generation.Id);
        Assert.Equal(AiGenerationStatus.Failed, saved.Status);
        Assert.Equal("cancelled", saved.ErrorCode);
        Assert.False(await db.ContentDrafts.AnyAsync(d => d.Id == draft.Id));
        await Assert.ThrowsAsync<ConflictException>(() =>
            check.ServiceProvider.GetRequiredService<ContentGenerationService>()
                .GenerateAsync(new(product.Id, "en", key, key), default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AgentDecision_ConcurrentSnapshotsCommitOneOutcome(bool approveFirst)
    {
        await using var factory = CreateFactory(new FakeContentGenerator());
        var (product, _, _) = await SeedPublicationAsync(factory);
        using var approvalScope = factory.Services.CreateScope();
        var approvalStore = approvalScope.ServiceProvider.GetRequiredService<IAgentWorkflowStore>();
        var workflow = AgentWorkflow.Start(product.Id, "Rename product");
        workflow.RequestApproval("[]", "[]", "{}");
        await approvalStore.AddAsync(workflow, default);
        await approvalStore.SaveChangesAsync(default);
        using var rejectionScope = factory.Services.CreateScope();
        var rejectionStore = rejectionScope.ServiceProvider.GetRequiredService<IAgentWorkflowStore>();
        var rejected = (await rejectionStore.GetAsync(workflow.Id, default))!;
        var productForUpdate = (await approvalStore.GetProductAsync(product.Id, true, default))!;
        productForUpdate.UpdateDetails("Approved name", product.Brand, product.CategoryId, productForUpdate.Attributes);
        workflow.Approve();
        rejected.Reject();

        var winner = approveFirst ? approvalStore : rejectionStore;
        var loser = approveFirst ? rejectionStore : approvalStore;
        await winner.SaveChangesAsync(default);
        await Assert.ThrowsAsync<ConflictException>(() => loser.SaveChangesAsync(default));

        using var check = factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        Assert.Equal(approveFirst ? AgentWorkflowStatus.Completed : AgentWorkflowStatus.Rejected,
            (await db.AgentWorkflows.SingleAsync(w => w.Id == workflow.Id)).Status);
        Assert.Equal(approveFirst ? "Approved name" : product.Name,
            (await db.Products.SingleAsync(p => p.Id == product.Id)).Name);
    }

    [Fact]
    public async Task DocumentRetry_ExpiredAttemptCannotPublishOverReplacement()
    {
        var vectors = new FakeVectors();
        var indexing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vectors.BeforeUpsert = async () =>
        {
            vectors.BeforeUpsert = null;
            indexing.SetResult();
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(15));
        };
        await using var factory = CreateFactory(new FakeContentGenerator(), vectors);
        var (product, _, _) = await SeedPublicationAsync(factory);
        using var admin = factory.Services.CreateScope();
        var db = admin.ServiceProvider.GetRequiredService<ProductHubDbContext>();
        var queue = admin.ServiceProvider.GetRequiredService<IDocumentIngestionQueue>();
        var leases = admin.ServiceProvider.GetRequiredService<IDocumentIngestionLeases>();
        var doc = await queue.EnqueueAsync(
            new(product.Id, "guide.txt", "text/plain", "Store the bottle upright."u8.ToArray()), default);
        var attempt = (await leases.ClaimAsync(default))!;
        Assert.Equal(doc.Id, attempt.DocumentId);
        using var oldScope = factory.Services.CreateScope();
        var oldAttempt = oldScope.ServiceProvider.GetRequiredService<DocumentIngestionService>()
            .ProcessAsync(doc.Id, attempt.Content!, default, attempt.Token);
        try
        {
            await indexing.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await db.DocumentIngestionJobs.Where(j => j.DocumentId == doc.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(j => j.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            Assert.Null(await leases.ClaimAsync(default));
            using var retryScope = factory.Services.CreateScope();
            await retryScope.ServiceProvider.GetRequiredService<IDocumentIngestionQueue>()
                .RetryAsync(product.Id, doc.Id, default);
            var worker = ActivatorUtilities.CreateInstance<ProductHub.Api.Services.DocumentIngestionWorker>(factory.Services);
            Assert.True(await worker.RunNextAsync(default));
        }
        finally
        {
            resume.TrySetResult();
        }
        await Assert.ThrowsAsync<DocumentIngestionException>(() => oldAttempt);
        var saved = await db.KnowledgeDocuments.AsNoTracking().Include(d => d.Chunks)
            .SingleAsync(d => d.Id == doc.Id);
        Assert.Equal(DocumentIngestionStatus.Completed, saved.Status);
        Assert.Single(saved.Chunks);
        Assert.Equal("Succeeded", (await db.DocumentIngestionJobs.AsNoTracking()
            .SingleAsync(j => j.DocumentId == doc.Id)).Status);
        Assert.Single(vectors.Points);
        Assert.Contains(saved.Chunks.Single().Id, vectors.Points);
    }

    private WebApplicationFactory<Program> CreateFactory(
        IContentGenerator generator,
        FakeVectors? vectors = null
    ) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder
                .UseEnvironment("Testing")
                .ConfigureServices(services =>
                {
                    services.RemoveAll<ProductHubDbContext>();
                    services.RemoveAll<DbContextOptions<ProductHubDbContext>>();
                    services.AddDbContext<ProductHubDbContext>(options =>
                        options.UseSqlServer(database.ConnectionString)
                    );
                    services.RemoveAll<IContentGenerator>();
                    services.AddSingleton(generator);
                    services.RemoveAll<ITextEmbeddingGenerator>();
                    services.AddSingleton<ITextEmbeddingGenerator, FakeEmbeddings>();
                    services.RemoveAll<IVectorStore>();
                    services.AddSingleton<IVectorStore>(vectors ?? new FakeVectors());
                })
        );

    private sealed class FakeEmbeddings : ITextEmbeddingGenerator
    {
        public Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(
            IReadOnlyList<string> texts,
            CancellationToken ct
        ) =>
            Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(
                texts.Select(_ => new ReadOnlyMemory<float>(new float[] { 1 })).ToArray()
            );
    }

    private sealed class FakeVectors : IVectorStore
    {
        public IReadOnlyList<VectorSearchHit> Hits { get; set; } = [];
        public bool FailNextUpsert { get; set; }
        public Func<Task>? BeforeUpsert { get; set; }
        public HashSet<Guid> Points { get; } = [];

        public Task<IReadOnlyList<VectorSearchHit>> SearchAsync(
            ReadOnlyMemory<float> vector,
            int limit,
            Guid? productId,
            CancellationToken ct
        ) => Task.FromResult(Hits);

        public async Task UpsertAsync(IReadOnlyList<VectorDocument> documents, CancellationToken ct)
        {
            if (FailNextUpsert)
            {
                FailNextUpsert = false;
                throw new IOException("Simulated index failure");
            }
            if (BeforeUpsert is { } beforeUpsert)
                await beforeUpsert();
            Points.UnionWith(documents.Select(document => document.Id));
        }

        public Task DeleteDocumentAsync(Guid documentId, CancellationToken ct) =>
            Task.CompletedTask;

        public Task DeleteChunksAsync(IReadOnlyList<Guid> chunkIds, CancellationToken ct)
        {
            Points.ExceptWith(chunkIds);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeContentGenerator : IContentGenerator
    {
        public Exception? Error { get; init; }
        public int CallCount { get; private set; }
        public ProductContentContext? LastContext { get; private set; }

        public Task<GeneratedProductContent> GenerateAsync(
            ProductContentContext context,
            GenerationOptions options,
            CancellationToken cancellationToken
        )
        {
            CallCount++;
            LastContext = context;
            if (Error is not null)
                throw Error;
            return Task.FromResult(
                new GeneratedProductContent(
                    "Faktischer Titel",
                    "Kurze Beschreibung",
                    "Eine lÃ¤ngere, ausschlieÃŸlich faktische Beschreibung.",
                    ["Fakt eins", "Fakt zwei", "Fakt drei"],
                    10,
                    20
                )
            );
        }
    }
}
