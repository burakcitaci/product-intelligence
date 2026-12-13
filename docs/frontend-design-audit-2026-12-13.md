# ProductHub frontend harmonization audit

## DS-01 Audit

Reviewed the architecture overview, ADR 0005, the workspace guide, the UI/AI roadmap and the November acceptance report. Verified source and API handlers for review-queue freshness, draft workspace paging, saved evidence and storefront publication. The older workspace guide omitted the removed or superseded source condition present in the current review-queue query.

Queried the existing Graphify map before editing. The October map contained 455 nodes and no files from ProductHub.Web. The frontend dependency inventory came from the live imports. `main.tsx` composes the authentication, admin and viewer flows. `PageHeader` and workspace primitives serve the catalog, product and viewer layouts. TanStack powers the configurable draft list, and the same native table primitives serve the queue and model audit. The active theme entry point is `shadcn.css`. The app imports `auth.css`, `admin.css` and `workspace.css` for layouts and feature composition.

| Surface | Data and interactions | Loading, empty, stale and error states |
| --- | --- | --- |
| Sign-in at `/` | Auth session and sign-in endpoints. Email/password form and local demo-account presets. | Session lookup shows a status. Sign-in submits in place and shows a form error on failure. |
| Admin catalogs at `/` | Catalog summaries and product counts. Locally search names/descriptions, open a catalog or create one. | Loading skeletons, distinct empty collection/search states and the app error banner. |
| Review queue at `/?catalog=…` | Server search, status/language filters, counts and pagination. Open a product by name or add one to the catalog. Session preferences are scoped by account and catalog. | Skeletons, explicit empty filters and errors with retry. Stale content comes from product timestamps and source citations. |
| Product review at `/?catalog=…&product=…&language=…&draft=…` | Product facts, sources, jobs, saved drafts and evidence. Edit facts, upload and manage source revisions, generate, compare, edit, approve, reject or publish with the existing guards. | Deep-link loading, missing drafts, draft errors and explicit generation/document states. Active generation can reconnect without clearing the editor. |
| Draft history in product review | Product-wide server pages, locally filtered by selected language. TanStack filters, sorts, controls columns and selects loaded versions. The title opens a draft. | An empty language/page or local search has its own message. Draft requests use the workspace loading and error handling. Counts report visible rows. |
| Model audit in product review | Generation attempt endpoint for status/language filters, known pages and background refresh while jobs are active. A native disclosure shows metadata, retrieval and IDs. | Initial load, empty result and failure have distinct messages. A same-query snapshot retained after a failure shows the last successful load time. |
| Comparisons and evidence in product review | Generation experiments, saved draft/revision diffs and claim review reports. Users can inspect settings, citations, captured inputs and results. | Panels distinguish unavailable metadata, no comparison data, and generation failures. Saved diffs retain addition/deletion markup. |
| Viewer storefront at `/?catalog=…&language=…` | Authenticated catalog and storefront products endpoints. Card grid, language switching, paging and expandable facts. | Localized loading and empty states, a distinct request error and an unavailable-language badge. Uses the catalog count if the response count header is inaccessible. |

No reference screenshots were supplied. The existing green brand, neutral workspace and native content structures were the reference for visual decisions. The baseline uses the existing Acceptance Catalog and Acceptance Bottle fixtures. Dense evidence uses 31 invented Northwind Equipment products with overlapping statuses and both zero and nonzero facts. German approved storefront copy and a missing English description exercise the viewer. The current UI has no charts or timelines. Version diffs, labeled facts and generation/retrieval disclosures retain their specialized presentation.

## DS-02 Foundation and DS-03 Migration

- Centralized light and dark surfaces, interactive states, status colors, type and row density. The app follows the system theme. Both densities use 12 px table text. Row minimums are 32 and 44 px.
- Aligned title actions with the title row. At 390 px the old review-queue search took approximately 87 px and its placeholder clipped. The updated search uses the available row width. The queue retains the catalog breadcrumb and the title-level Add product action.
- Shared the named scroll region, numeric alignment, table hierarchy and numbered pagination across the three data tables. Kept queue and audit filtering and order server-side. Replaced draft history’s nested five-row pagination with one footer for the API page. The loaded versions remain selectable and sortable, with their scope stated on screen.
- Preserved viewer cards and made loading, errors and unavailable approved copy visibly distinct. The latest known catalog count covers cross-origin responses that withhold the count header from browser JavaScript.
- Removed six legacy stylesheets after checking imports and usages. Five had no live imports. The last was an imported legacy workspace stylesheet with its remaining sign-in styling consolidated into `auth.css`. Shared UI imports are checked for feature dependencies and all native table markup is rooted in the table primitives.

## DS-04 Verification

The fixture capture test writes screenshots under `.artifacts/design-system` when `PRODUCTHUB_DESIGN_CAPTURE` is set. The before and after comparisons use the same route, fixture and viewport for the first four groups below.

| Screens | Route and state | Viewport |
| --- | --- | --- |
| `catalogs-1365` | Admin catalog list, populated, light | 1365 × 900 |
| `queue-1365`, `queue-900`, `queue-390` | Review queue, German, all products, one pending product, light | 1365 × 900, 900 × 900, 390 × 844 |
| `queue-empty-390` | Review queue with Missing facts selected, no matches, light | 390 × 844 |
| `product-review-390` | Pending German draft, source facts and draft history, light | 390 × 844 |
| `product-review-dark-390` | Same product and draft with a dark system theme | 390 × 844 |
| `queue-dense-900`, `queue-dense-dark-900` | First page of 31 products, including pending, missing, stale and published content | 900 × 900 |
| `storefront-de-900` | Viewer with published German copy | 900 × 900 |
| `sign-in-390` | Signed out, demo form, light | 390 × 844 |

The browser suite uses a same-origin fixture by default. Set `PLAYWRIGHT_CHANNEL` to choose an installed browser, `PRODUCTHUB_TEST_PORT` to choose a free loopback port and `PRODUCTHUB_DESIGN_CAPTURE` to opt into screenshots.

## DS-05 Documentation

The [ProductHub design system](design-system.md) is linked from the README’s frontend contribution instructions. It records theme roles, densities, layouts, accessibility expectations, and the distinct presentation for facts, diffs and storefront cards.
