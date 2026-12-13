# ProductHub frontend design system

ProductHub uses React, Tailwind, shadcn primitives, Radix for composite controls, Lucide icons and TanStack Table for configurable tables. The workspace and storefront share PageLayout, PageHeader, form controls and status styles. Keep feature data, authorization, labels and callbacks in the consuming feature.

## Theme and typography

`src/ProductHub.Web/src/shadcn.css` is the theme entry point. The browser’s color scheme controls light and dark by default. Root classes `.light` and `.dark` support explicit overrides for embedding and verification.

| Role | Convention |
| --- | --- |
| Surfaces | `background` is the page, `card` is an in-flow panel, `muted` is a table header or quiet inset, and `popover` is a floating surface. Give floating menus, dialogs and selection controls the shared shadow. |
| Text | Use `foreground` for primary text, `muted-foreground` for supporting text and `primary` for actions and links. |
| Boundaries and states | Use `border` for dividers and `input` for control boundaries. Apply `accent` for hover, `secondary` for a selected surface, `ring` for a solid 2 px keyboard focus outline, and `destructive` with `aria-invalid` for invalid controls. Pair validation messages with the field. |
| Type | Page titles scale from 23 to 28 px. Section titles use 16 px, body text uses 14 px, action labels use 13 px, and captions and table type use 12 px. Table headers use semibold weight. Use `code` or the technical font for identifiers and tabular digits for comparable numbers. |
| Spacing and controls | Use the 4 px Tailwind spacing scale for new layouts. Shared buttons support 32, 36 and 40 px heights, with a 36 px icon variant. Inputs and selects use 36 px. Use the theme’s small, medium and panel radius roles. |
| Icons | Use Lucide. Shared action icons are 16 px. Give icon-only buttons an accessible name and a tooltip or title when the action needs an explanation. |

Use readable labels with every status. Pass `tone` to `Badge` or apply `data-tone` to a callout, diff, or highlight. Reserve raw colors for theme values and documented external assets. The branded sign-in panel uses the theme’s brand roles.

| Tone | ProductHub meaning and examples |
| --- | --- |
| Success | Published or approved draft, successful attempt, ready source, inserted text |
| Warning | Pending review, evidence that requires attention |
| Critical | Rejected draft, failed attempt, processing failure, deleted text |
| Information | Queued or running generation, evidence highlighting |
| Unknown | Status or metadata the application cannot classify |
| Stale | A changed or superseded source, or a retained audit snapshot whose refresh failed |
| Unavailable | Missing published language, absent model metadata, or a cancelled operation |

## Layout and tables

Place breadcrumbs above the title row. Align the main action with its title and allow the row to wrap when space runs out. Keep related search and filter controls together. Preserve deep links and guarded draft navigation when changing an entry point.

- Use `components/ui/table.tsx` for the named scroll region, native table elements, separators, and density. Standard rows start at 44 px and compact rows start at 32 px. Header and cell type stay at 12 px in both densities. Wrapped content and larger controls may extend a row. Use `data-align="numeric"` for comparable values.
- Use the typed TanStack `DataTable` for configurable columns, sorting and selection over loaded rows. The draft history filters and sorts loaded versions in the selected language. Its pagination follows the product-wide API pages, which may also contain the deep-linked draft.
- The queue and generation audit use API result order and totals. Their feature components own server filters and refresh. Use the shared pagination footer for known page totals and keep the requested page through refresh when it remains valid. Clear or clamp the page when the query changes.
- Put navigation on the product name or draft title. Keep model-audit attempt details in a native disclosure and expose the full attempt identifier there. On phones, keep table overflow inside the named region. The region and its controls remain keyboard reachable.
- Display loading, an empty result, observed zero, unavailable values and errors using their own labels. An audit snapshot retained after a refresh error carries its last successful load time. The review queue’s stale content flag describes publication freshness.
- Keep catalog and storefront collections as cards. Keep source facts as labeled rows and version/revision differences as text with insertion and deletion semantics. The current frontend has no chart surface. Future charts should use labeled units, stable series colors, distinguish thresholds and leave gaps for missing observations.

## Contribution checks

Keep palette values in the theme, share native table markup and keep UI primitives independent of features. `npm test` checks these boundaries. Use the browser suite to verify keyboard operation, narrow-layout overflow, table density and rendered contrast in both color schemes. Build and test from `src/ProductHub.Web`.

The [frontend harmonization audit](frontend-design-audit-2026-12-13.md) records the route inventory, fixture coverage and refactor decisions. The [review workspace guide](ui-review-workspace.md) describes the product behavior.
