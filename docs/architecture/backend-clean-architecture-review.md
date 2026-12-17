# Backend Clean Architecture and Clean Code review

## Execution plan

**Goal.** Assess whether ProductHub’s business rules can change independently of ASP.NET Core, EF Core, SQL Server, and model providers. Identify code where a reader must reconstruct business rules from names, control flow, mutable state, or duplicated implementations. The review covers the four backend projects and their test suites with emphasis on workflows that write data or call external services.

| Step | Work | Evidence and completion criteria |
| --- | --- | --- |
| 1. Establish the baseline | Record the checkout, read the architecture overview and workflow documentation, check project references, and run the backend build and test suites. Compare the existing dependency map with current source. | Record the exact build and test outcomes, including environmental blockers. Use project files and source for dependency conclusions. |
| 2. Verify dependency direction | Inspect the Domain and Application project files and imports. Locate the composition root and check what controllers, middleware, and hosted workers resolve directly. Inspect port signatures for assumptions about SQL, change tracking, transport, or provider SDKs. | Map the existing and intended reference directions. Identify each verified boundary crossing and the caller affected. |
| 3. Trace the principal workflows | Follow catalog and product writes, draft editing and review, generation and comparison jobs, document ingest and retrieval, and agent proposal approval. Identify who validates inputs, owns state transitions, writes data, and translates failures. | Cite the decisive source locations for each material finding. For retries and concurrent writes, trace the state before and after each transaction or external call. |
| 4. Review the code within those boundaries | Inspect names, method responsibilities, abstraction level, hidden mutations, validation, duplicate decisions, cancellation, and test seams. Examine large classes through the workflows they own. | Tie each recommendation to a concrete maintenance or correctness cost and name the behavior the refactor must preserve. |
| 5. Check coverage against risks | Map unit and integration tests to the reviewed entry points. Look for coverage of invalid transitions, idempotency, external-call failure, cancellation, lease ownership, optimistic concurrency, and older clients. | Identify the smallest missing regression test for each proposed behavior-sensitive change. Record what execution verified and what source inspection established. |
| 6. Sequence the refactors | Order changes by business impact and dependency, with one behavior or boundary per change. Specify the owning layer, the intended seam, and the verification needed before extracting more code. | Deliver severity-ranked findings and a staged backlog. Each stage has an exit criterion and can be verified independently. |

### Target boundaries

- **Domain** owns invariants, business state transitions, and value types. It runs without a host, persistence provider, or remote dependency.
- **Application** depends on Domain and owns named use cases, provider-neutral ports, coordination, and rules about which work must succeed together. Its tests can drive use cases through the same inputs as the API.
- **Infrastructure** depends on Application and Domain. It implements SQL queries, atomic writes, provider adapters, and security primitives. Adapter-specific exceptions and response formats are translated at their boundary.
- **API** invokes Application, translates HTTP requests and outcomes, and wires runtime adapters at startup. Hosted workers supply lifetime and scheduling around an application operation or a cohesive runtime adapter.

### Refactor acceptance criteria

- Keep HTTP routes, status codes, response shapes, and compatibility behavior covered by existing callers unless a finding calls for an explicit contract change.
- Preserve documented draft, publication, job, and source invariants. Test transaction boundaries and concurrent or retried operations against SQL Server when the behavior depends on it.
- Build the solution and run the unit and integration suites using the CI configuration. Use deterministic fakes for provider-dependent use cases and isolate any live provider verification.
- Add boundary checks and targeted regression tests at the seams changed by the refactor. Each check must protect a business rule or a concrete dependency direction.

## Implementation

The backend now delegates draft commands, comparison preparation, source regeneration, credential verification, and job execution to Application. Infrastructure owns the query projections, lease writes, provider health probes, and credential adapters. The API still owns routing, HTTP responses, and cookies.

Generation failure writes discard staged drafts and update only an in-progress audit record. Agent decisions use the workflow status as an optimistic concurrency token. Document processing checks the current lease in the same transaction as each SQL write and removes only unpublished vector IDs from a failed attempt.

Comparison replay returns the same job IDs, including when two requests submit the same key concurrently. Source regeneration retains per-draft commits and idempotent retry. Draft revision responses retain their existing fields. The agent concurrency token and draft collection changes use the existing SQL columns.

The implementation’s Release build passed with zero warnings and errors. Windows application control blocked both rebuilt test assemblies and the EF model comparison with `0x800711C7`. Running the expanded test suites and comparing the EF model remain verification steps for a permitted environment.

## Review results

Reviewed on 2026-12-15 at commit `d6b1023`. The four-project dependency graph points inward. Domain has no project or package references, Application references Domain, and Infrastructure implements application ports. API legitimately references Infrastructure for startup wiring. The boundary breaks inside the API, where several endpoints and both workers execute persistence and workflow policy directly. The most urgent work is to make the existing write guarantees explicit and enforce them at commit time.

- Use the product and catalog endpoints as examples of HTTP translation followed by an application operation. The audit controller already shows how to keep a SQL-backed read behind an application-owned query interface. [ProductsController](../../src/ProductHub.Api/Controllers/ProductsController.cs#L10), [CatalogsController](../../src/ProductHub.Api/Controllers/CatalogsController.cs#L10), [GenerationAuditController](../../src/ProductHub.Api/Controllers/GenerationAuditController.cs#L10)
- Preserve the provider-neutral generation and knowledge ports, the draft and document state transitions, and the serializable publication transaction. These are existing seams for isolated tests and incremental refactoring. [IContentGenerator](../../src/ProductHub.Application/Content/IContentGenerator.cs#L3), [Knowledge contracts](../../src/ProductHub.Application/Knowledge/KnowledgeContracts.cs), [ContentDraft](../../src/ProductHub.Domain/Content/ContentDraft.cs#L81), [KnowledgeDocument](../../src/ProductHub.Domain/Knowledge/KnowledgeDocument.cs#L71), [Publication transaction](../../src/ProductHub.Infrastructure/Persistence/ContentGenerationStore.cs#L111)

### Findings

P1 denotes a data or business invariant that can fail under cancellation or concurrency. P2 denotes a boundary or contract that raises change risk. P3 denotes localized cleanup.

#### P1 · Failure recording can save a draft from a cancelled write

Generation marks its audit record successful, stages the draft in the same store, and then saves both with the caller’s token. If cancellation interrupts the save before commit, the catch changes the generation to failed and calls `SaveChangesAsync(CancellationToken.None)` on the same EF context. A staged draft can still be tracked as added when that retry runs. This permits a failed generation with a saved draft, which also conflicts with replay logic that returns an existing draft before considering its generation status.

Give the store distinct operations for committing a successful draft and recording failure. Record failure in an isolated unit of work conditional on the generation still being in progress. For uncertain commits, re-read persisted state before deciding the outcome. Add a SQL-backed regression test that cancels after staging the draft and before the successful commit. Assert consistent generation, draft, replay, and worker status. [Success and cancellation](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L233), [Failure write](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L508), [Replay](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L35), [Shared EF context](../../src/ProductHub.Infrastructure/Persistence/ContentGenerationStore.cs#L78)

#### P1 · Agent approval and rejection can both accept the same pending proposal

Concurrent requests can load the same `AwaitingApproval` workflow. Each domain transition succeeds against its own copy. Approval writes the product and workflow together, while rejection writes only the workflow. The workflow mapping has no concurrency token, so a rejection that commits after approval can leave a rejected workflow attached to a product that already changed. The existing `AppliesProposalExactlyOnce` test uses a shared in-memory object and exercises sequential calls.

Make the decision conditional on the persisted workflow version or pending status in the same transaction as the product update. Surface a losing decision as a conflict. Add a SQL integration test with two independent contexts reading the same pending proposal, exercise both commit orders, and assert that the recorded decision agrees with the product state. [Approve and reject use cases](../../src/ProductHub.Application/Agents/AgentWorkflowService.cs#L136), [Workflow mapping](../../src/ProductHub.Infrastructure/Persistence/AgentWorkflowConfiguration.cs#L10), [EF store](../../src/ProductHub.Infrastructure/Persistence/AgentWorkflowStore.cs#L13), [Sequential unit test](../../tests/ProductHub.UnitTests/Agents/AgentWorkflowServiceTests.cs#L52)

#### P1 · A document lease protects the job row but leaves document writes exposed

The worker checks the lease token when renewing and finalizing the job. The processing service receives only a document ID and cancellation token. Its stage, failure, and completion writes have no attempt identity. After expiry and retry, the document can return from `Pending` through `Failed` to `Pending` while the old worker still holds its original pending copy. The status concurrency token then matches again. An expired attempt can still change the document or write vectors while the replacement attempt owns the job.

Carry the attempt identity through document writes. Commit completion or failure only if the caller still owns the attempt, and make vector cleanup specific to the attempt’s writes. For external writes, retain SQL as the authoritative publication point for searchable chunks. Test expiry and retry while an old attempt is paused during indexing, then let both attempts finish. Assert that the new attempt owns the visible document, job state, and evidence. [Recovery and lease claim](../../src/ProductHub.Api/Services/DocumentIngestionWorker.cs#L41), [Fenced job finalization](../../src/ProductHub.Api/Services/DocumentIngestionWorker.cs#L128), [Document and vector writes](../../src/ProductHub.Application/Knowledge/DocumentIngestionService.cs#L40), [Uncancelled failure write](../../src/ProductHub.Application/Knowledge/DocumentIngestionService.cs#L223), [Document concurrency configuration](../../src/ProductHub.Infrastructure/Persistence/KnowledgeDocumentConfiguration.cs#L23), [Retry transition](../../src/ProductHub.Infrastructure/Knowledge/DocumentIngestionQueue.cs#L52)

#### P2 · Comparison and source-impact endpoints own application policy and SQL

`GenerationExperimentsController.Create` validates variants, retrieves and freezes evidence, records revisions, serializes jobs, and interprets SQL Server uniqueness errors. It repeats the query and context construction from single generation. A regular replay returns job IDs, while the duplicate-key catch returns only the comparison ID. `SourceImpactController` embeds a SQL Server JSON query and loops through separate enqueue operations. A later enqueue failure can leave earlier jobs committed.

Move each workflow behind a named application use case. Reuse a single generation input preparation operation for live and frozen inputs, with comparison retaining its evidence reuse by retrieval mode. Let an Infrastructure adapter own the comparison insert and reload the winning batch on a duplicate key. Decide and test the source regeneration batch contract before changing its per-draft write behavior. Move draft-workspace and storefront projections into query adapters and preserve their filtering, paging, and response fields. [Comparison create](../../src/ProductHub.Api/Controllers/GenerationExperimentsController.cs#L25), [Duplicate replay responses](../../src/ProductHub.Api/Controllers/GenerationExperimentsController.cs#L146), [Single generation context](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L116), [Source impact query and commands](../../src/ProductHub.Api/Controllers/SourceImpactController.cs#L19), [Draft workspace](../../src/ProductHub.Api/Controllers/DraftWorkspaceController.cs#L12), [Storefront](../../src/ProductHub.Api/Controllers/StorefrontController.cs#L11)

#### P2 · Worker scheduling, persistence, and job state share the same methods

The generation worker polls, claims leases, runs the application operation, reports progress, classifies failures, finalizes, and reconciles expired jobs. State changes are string-valued SQL updates spread between the worker and queue service. `RunNextAsync` returns `true` both when a job runs and when another worker wins the claim. A caller has to infer what the result means and read each update to understand the legal transitions. The document worker also mixes scheduling, recovery, lease writes, and orchestration.

Keep polling and host cancellation in the hosted services. Put claim, renewal, progress, and terminal writes behind feature-specific ports with typed outcomes. Keep decisions such as whether an interrupted generation can safely be retried in an independently testable application operation. Preserve the existing SQL predicates, stored status strings, and the precedence of a committed draft during recovery. [Generation claim and run](../../src/ProductHub.Api/Services/GenerationJobWorker.cs#L48), [Generation recovery](../../src/ProductHub.Api/Services/GenerationJobWorker.cs#L243), [Queued cancellation](../../src/ProductHub.Infrastructure/Content/GenerationJobService.cs#L109), [Document claim and run](../../src/ProductHub.Api/Services/DocumentIngestionWorker.cs#L41)

#### P2 · The generation service owns unrelated draft and audit changes

`ContentGenerationService` has 629 lines. Its public surface covers model execution, draft queries, editing, approving, rejecting, publishing, copying, revision history, and audit metadata. The generation method alone builds retrieval inputs, maps evidence, manages progress, invokes inference, and persists success or failure. `ReviewAsync` takes approval, acknowledgement, and publication flags. Callers need positional booleans to identify a domain action. The service and its broad store change for both model-provider orchestration and human review policy.

Extract generation, named draft commands, and draft queries along their actual transaction boundaries. Introduce explicit approve, reject, and publish operations. Keep HTTP’s combined approve-and-publish option and its atomic write. Reuse claim reassessment across edit and copy. Keep the existing legacy revision fallback and add a draft revision DTO with the same JSON fields. Protect the aggregate’s public mutable highlights and revisions with read-only views when the EF mapping has a round-trip test. [Generation method](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L20), [Review commands](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L294), [Revision reads and copy](../../src/ProductHub.Application/Content/ContentGenerationService.cs#L410), [Persistence port](../../src/ProductHub.Application/Abstractions/IContentGenerationStore.cs#L6), [Revision HTTP contract](../../src/ProductHub.Api/Controllers/ContentDraftsController.cs#L102), [Draft collections](../../src/ProductHub.Domain/Content/ContentDraft.cs#L40)

#### P2 · Application ports expose persistence mechanics and permit missing dependencies

`IProductRepository.SetOriginalRowVersion` makes the caller set EF’s original tracked value before saving. `ProductService` also constructs a create command with a fabricated SKU to validate an update. The catalog repository is optional, so the create use case can skip catalog validation when manually constructed. Application options also carry Ollama and Qdrant endpoints, and the readiness controller uses provider-specific URLs and response parsing directly. Application declares `Microsoft.Extensions.AI` while its C# code uses its own provider contract.

Express the product write as a save with an expected opaque version and leave original-value tracking inside Infrastructure. Validate shared product details directly and make catalog lookup explicit when a catalog ID is supplied. Move provider options and health probes beside the adapters while preserving configuration keys. Check which logging and options packages Application genuinely uses before removing the model SDK package. [Product port](../../src/ProductHub.Application/Abstractions/IProductRepository.cs#L6), [EF original value](../../src/ProductHub.Infrastructure/Persistence/ProductRepository.cs#L17), [Product validation](../../src/ProductHub.Application/Products/ProductService.cs#L6), [Update validation](../../src/ProductHub.Application/Products/ProductService.cs#L60), [Readiness probes](../../src/ProductHub.Api/Controllers/GenerationReadinessController.cs#L12), [Provider options](../../src/ProductHub.Application/Knowledge/RagSettings.cs#L3), [Application package references](../../src/ProductHub.Application/ProductHub.Application.csproj#L1)

#### P3 · Login combines credential verification and HTTP session issuance

`AuthController.Login` normalizes the email, queries EF, and verifies the hash in the same method that issues a cookie. Extract credential verification to an application operation with an account lookup and verifier. Keep claims, cookie settings, `Me`, and logout in the HTTP adapter. Cover the existing successful login, invalid-credential response, and remember-me behavior before changing the boundary. [AuthController](../../src/ProductHub.Api/Controllers/AuthController.cs#L13)

### Implementation order

| Stage | Changes | Exit criteria |
| --- | --- | --- |
| 1. Guard writes | Fix generation failure recording, agent decision concurrency, and document attempt fencing as independent changes. | Run SQL regressions for cancellation before commit, concurrent approve and reject, and late completion after lease expiry. Keep SQL publication rollback and normal job recovery green. |
| 2. Establish the first application-owned feature boundary | Move comparison creation and reads behind application contracts. Extract one shared generation input preparation operation. Move source impact, draft workspace, and storefront reads into feature-specific query adapters. | Same routes and configured behavior. Concurrent comparison requests return the winning jobs. Tests verify a shared snapshot, options, facts toggle, retrieval mode, and paging. Source regeneration’s batch behavior has a written contract and test. |
| 3. Narrow worker and draft responsibilities | Extract worker operations around the tested write guarantees. Split generation from human draft actions and history reads. Return an explicit revision response and encapsulate draft collections. | Worker coverage includes cancellation, lease loss, and restart. Contract coverage includes warning acknowledgement, combined approval and publication, older drafts, and revision history. |
| 4. Finish the smaller adapter boundaries | Clean up product validation and concurrency ports. Move provider readiness and credential verification behind application-facing contracts. Add an automated dependency check once the controller and worker boundaries are in place. | API handlers have no EF or SQL imports. The composition root still wires adapters. Domain and Application remain free of outward project references and framework-specific transport or provider types. |

### Verification

| Check | Result |
| --- | --- |
| Project references and workflow traces | Verified against the checked-out project files and source. Used the 2026-10-27 Graphify snapshot to locate dependencies. Current source drove the findings. |
| Release build | Passed on .NET SDK 10.0.401 with zero warnings and zero errors using `dotnet build ProductHub.slnx -c Release --no-restore -m:1 -nr:false`. Single-node MSBuild succeeded after the default invocation failed in this environment. |
| Release unit tests | 102 passed using `dotnet test tests/ProductHub.UnitTests/ProductHub.UnitTests.csproj -c Release --no-build --no-restore`. |
| Release integration tests | Windows application control blocked loading the integration-test assembly during discovery with `0x800711C7`. Docker’s engine pipe was also inaccessible in this session. The P1 findings are source-verified risks and await SQL execution. |

Existing tests worth carrying forward cover publication rollback, cancellation during inference, job replay and recovery, failed vector writes and retry, and comparison snapshot reuse. The new acceptance cases target the intervals those tests leave open. [Backend CI](../../.github/workflows/ci.yml#L12), [Job cancellation test](../../tests/ProductHub.IntegrationTests/ContentDraftApiTests.cs#L578), [Publication rollback test](../../tests/ProductHub.IntegrationTests/ContentDraftApiTests.cs#L837), [Document retry test](../../tests/ProductHub.IntegrationTests/ContentDraftApiTests.cs#L989), [Comparison snapshot test](../../tests/ProductHub.IntegrationTests/ContentDraftApiTests.cs#L1030)
