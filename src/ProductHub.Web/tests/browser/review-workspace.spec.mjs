import { test, expect } from "@playwright/test";

const catalogId = "11111111-1111-1111-1111-111111111111";
const productId = "22222222-2222-2222-2222-222222222222";
const currentId = "33333333-3333-3333-3333-333333333333";
const pendingId = "44444444-4444-4444-4444-444444444444";

async function mockWorkspace(page) {
  const product = {
    id: productId,
    sku: "AX-900",
    name: "Acceptance Bottle",
    brand: "Test brand",
    catalogId,
    attributes: [{ name: "Capacity", value: "750", unit: "ml" }],
    rowVersion: "AQ==",
    updatedAt: "2026-11-04T10:00:00Z",
  };
  const draft = (id, title, isCurrent, status, createdAt) => ({
    id,
    version: 1,
    productId,
    generationId: id,
    language: "de",
    title,
    shortDescription: title,
    longDescription: `${title}. Edelstahl.`,
    highlights: ["Edelstahl"],
    isCurrent,
    status,
    createdAt,
  });
  const state = {
    product,
    calls: [],
    history: {},
    experiments: [],
    comparisonSubmissions: [],
    jobs: [],
    approvals: [],
    superseded: false,
    failNextEnqueue: false,
    hideJobs: false,
    submissions: [],
    drafts: [
      draft(pendingId, "Kapazität 1000 ml", false, 0, "2026-11-04T12:00:00Z"),
      draft(currentId, "Kapazität 750 ml", true, 1, "2026-11-03T12:00:00Z"),
    ],
  };
  await page.route("**/api/**", async (route) => {
    const request = route.request(),
      url = new URL(request.url()),
      path = url.pathname,
      method = request.method();
    if (
      method === "GET" &&
      (path === "/api/products" || path === `/api/products/${productId}`) &&
      state.productGate
    )
      await state.productGate;
    state.calls.push(path);
    const headers = {
      "access-control-allow-origin": request.headers().origin ?? "http://127.0.0.1:5197",
      "access-control-allow-credentials": "true",
      "access-control-allow-headers": "content-type,idempotency-key",
      "access-control-allow-methods": "GET,POST,PUT,DELETE,OPTIONS",
    };
    if (method === "OPTIONS") return route.fulfill({ status: 204, headers });
    let value;
    if (path === "/api/auth/me" && state.signedOut)
      return route.fulfill({ status: 401, headers });
    if (path === "/api/auth/me")
      value = {
        id: "admin-test",
        displayName: "Acceptance Admin",
        role: state.role ?? "Admin",
        email: "admin@example.test",
      };
    else if (path === "/api/catalogs")
      value = [
        {
          id: catalogId,
          name: "Acceptance Catalog",
          description: "Browser acceptance fixtures",
          productCount: 1,
        },
      ];
    else if (path.includes("/api/storefront/catalogs/")) {
      if (state.storefrontGate) await state.storefrontGate;
      if (state.storefrontError) return route.fulfill({ status: 503, headers });
      value = url.searchParams.get("language") === "de" ? [{
        ...product,
        approvedContent: {
          title: "Isolierflasche aus Edelstahl",
          shortDescription: "Fasst 750 ml und hält Getränke warm.",
          highlights: ["Edelstahl", "750 ml Fassungsvermögen"],
        },
      }] : [product];
    } else if (path.endsWith("/review-queue")) {
      if (state.queueError) return route.fulfill({ status: 503, headers });
      const search = (url.searchParams.get("search") ?? "").toLowerCase();
      const language = url.searchParams.get("language");
      const filter = url.searchParams.get("filter");
      const all = (state.queueRows ?? [{
        product,
        pendingCount: language === "de" ? 1 : 0,
        missingLanguage: language !== "de",
        missingFacts: false,
        staleContent: false,
      }]).filter(({ product }) =>
        `${product.name} ${product.sku} ${product.brand}`.toLowerCase().includes(search),
      );
      const pending = all.filter((row) => row.pendingCount > 0);
      const missingLanguage = all.filter((row) => row.missingLanguage);
      const missingFacts = all.filter((row) => row.missingFacts);
      const stale = all.filter((row) => row.staleContent);
      const items = ({ pending, "missing-language": missingLanguage, "missing-facts": missingFacts, stale })[filter] ?? all;
      const pageSize = 25;
      const totalPages = Math.ceil(items.length / pageSize);
      const page = Math.min(Number(url.searchParams.get("page") ?? 1), Math.max(1, totalPages));
      value = {
        items: items.slice((page - 1) * pageSize, page * pageSize),
        counts: {
          all: all.length,
          pending: pending.length,
          missingLanguage: missingLanguage.length,
          missingFacts: missingFacts.length,
          stale: stale.length,
        },
        page,
        pageSize,
        totalPages,
        totalCount: items.length,
      };
    } else if (path === "/api/products")
      value = { items: [product], page: 1, pageSize: 100, totalCount: 1 };
    else if (path === `/api/products/${productId}`) value = product;
    else if (path.endsWith("/generations")) {
      if (state.auditError) return route.fulfill({ status: 503, headers });
      const attempts = state.attempts ?? [];
      const status = url.searchParams.get("status"),
        language = url.searchParams.get("language");
      const items = attempts.filter(
        (item) =>
          (!status ||
            status === "all" ||
            item.status.toLowerCase() === status.toLowerCase()) &&
          (!language || language === "all" || item.language === language),
      );
      value = {
        items,
        page: 1,
        pageSize: 25,
        totalCount: items.length,
        totalPages: items.length ? 1 : 0,
      };
    } else if (path.endsWith("/generation-jobs")) {
      if (method === "POST") {
        const key = request.headers()["idempotency-key"];
        state.submissions.push(key);
        if (!state.jobs.some((job) => job.idempotencyKey === key))
          state.jobs.push({
            id: "job-browser",
            productId,
            status: "Running",
            stage: "Generating",
            cancellationRequested: false,
            idempotencyKey: key,
          });
        if (state.failNextEnqueue) {
          state.failNextEnqueue = false;
          state.hideJobs = true;
          return route.abort("failed");
        }
        state.hideJobs = false;
      }
      value =
        method === "POST" ? state.jobs[0] : state.hideJobs ? [] : state.jobs;
    } else if (path === "/api/generation/readiness")
      value = {
        defaultModel: "qwen3:8b",
        models: [
          { name: "qwen3:8b", available: !state.offline },
          { name: "llama3.1:8b", available: !state.offline },
        ],
        generationAvailable: !state.offline,
        retrievalAvailable: true,
        embeddingAvailable: true,
        vectorAvailable: true,
      };
    else if (path.endsWith("/draft-workspace"))
      value = {
        items: state.drafts,
        page: 1,
        totalPages: 1,
        totalCount: state.drafts.length,
        generations: Object.fromEntries(
          state.drafts.map((draft) => [
            draft.id,
            {
              model: "qwen3:8b",
              promptVersion: "product-description-v4",
              includeFacts: true,
              retrievalMode: "Advanced",
              groundingMode: "AdvancedRag",
            },
          ]),
        ),
      };
    else if (path.endsWith("/revisions")) {
      const draft = state.drafts.find((d) => d.id === path.split("/")[3]);
      value = state.history[draft.id] ?? [
        { ...draft, version: 1, origin: "AI", savedAt: draft.createdAt },
      ];
    } else if (path.endsWith("/experiments")) {
      if (method === "POST") {
        const body = request.postDataJSON();
        state.comparisonSubmissions.push(body);
        state.experiments = body.variants.map((variant, index) => ({
          ...variant,
          experimentId: request.headers()["idempotency-key"],
          jobId: `comparison-${index}`,
          status: "Succeeded",
          draftId: index === 0 ? pendingId : currentId,
          language: "de",
          createdAt: new Date().toISOString(),
          metadata: {
            model: variant.model,
            promptVersion: "product-description-v4",
            retrievalMode: variant.retrievalMode,
            groundingMode: "FactsOnly",
            includeFacts: true,
            retrievedChunkCount: index,
            durationMs: 100,
            inputTokens: 10,
            outputTokens: 20,
          },
        }));
      }
      value = state.experiments;
    } else if (path.endsWith("/drafts")) value = state.drafts;
    else if (/^\/api\/drafts\/[^/]+$/.test(path) && method === "GET")
      value = state.drafts.find((draft) => draft.id === path.split("/")[3]);
    else if (path.endsWith("/generation"))
      value = {
        id: "audit",
        model: "qwen3:8b",
        promptVersion: "product-description-v4",
        includeFacts: true,
        groundingMode: "AdvancedRag",
        retrievalMode: "Advanced",
        status: "Succeeded",
        startedAt: "2026-11-04T12:00:00Z",
        correlationId: "browser",
        retrievalSources: [],
        retrievalStatus: "Succeeded",
        retrievedChunkCount: 0,
        retrievedDocumentCount: 0,
      };
    else if (path.endsWith("/documents"))
      value = [
        {
          id: "doc-old",
          fileName: "old.md",
          status: 1,
          createdAt: "2026-11-03T00:00:00Z",
          supersededByDocumentId: state.superseded ? "doc-new" : null,
        },
        {
          id: "doc-new",
          fileName: "new.md",
          status: 1,
          createdAt: "2026-11-04T00:00:00Z",
        },
      ];
    else if (path.endsWith("/supersede")) {
      state.superseded = true;
      value = {};
    } else if (path.endsWith("/approve") && method === "POST") {
      const body = request.postDataJSON();
      state.approvals.push(body);
      state.drafts = state.drafts.map((d) =>
        d.id === pendingId
          ? {
              ...d,
              status: 1,
              version: d.version + 1,
              isCurrent: Boolean(body.publish),
              review: d.review
                ? { ...d.review, warningsAcknowledged: true }
                : null,
            }
          : body.publish
            ? { ...d, isCurrent: false }
            : d,
      );
      value = state.drafts.find((d) => d.id === pendingId);
    } else if (path.endsWith("/copy") && method === "POST") {
      const source = state.drafts.find((d) => d.id === path.split("/")[3]);
      const body = request.postDataJSON();
      const revision =
        state.history[source.id]?.find(
          (row) => row.version === body.revision,
        ) ?? source;
      value = {
        ...source,
        ...revision,
        id: "55555555-5555-5555-5555-555555555555",
        sourceDraftId: source.id,
        status: 0,
        isCurrent: false,
        version: 1,
      };
      state.drafts.unshift(value);
    } else if (path.startsWith("/api/drafts/") && method === "PUT") {
      const id = path.split("/")[3],
        body = request.postDataJSON();
      const original = state.drafts.find((d) => d.id === id);
      if (body.version !== undefined && body.version !== original.version)
        return route.fulfill({
          status: 409,
          json: {
            detail:
              "This draft changed in another session. Reload it before saving or reviewing.",
          },
          headers,
        });
      const history = state.history[id] ?? [
        { ...original, origin: "AI", savedAt: original.createdAt },
      ];
      value = { ...original, ...body, version: original.version + 1 };
      state.history[id] = [
        ...history,
        { ...value, origin: "Edit", savedAt: new Date().toISOString() },
      ];
      state.drafts = state.drafts.map((d) => (d.id === id ? value : d));
      value = state.drafts.find((d) => d.id === id);
    } else if (path.endsWith("/cancel")) {
      state.jobs = state.jobs.map((j) => ({
        ...j,
        status: "Cancelled",
        stage: "Cancelled",
      }));
      value = state.jobs[0];
    } else
      return route.fulfill({
        status: 404,
        json: { detail: `Unmocked API route ${method} ${path}` },
        headers,
      });
    return route.fulfill({
      status:
        method === "POST" && path.endsWith("/generation-jobs") ? 202 : 200,
      json: value,
      headers,
    });
  });
  return state;
}
async function openProduct(page) {
  await page.goto(`/?catalog=${catalogId}&product=${productId}&language=de`);
  await expect(
    page.getByRole("heading", { name: "Acceptance Bottle", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true }),
  ).toBeVisible();
}

function populateQueue(state) {
  const names = ["QuietBurr Kaffeemühle", "Trail flask", "Replacement gasket", "Insulated travel mug"];
  state.queueRows = Array.from({ length: 31 }, (_, index) => {
    const number = index + 1;
    const missingFacts = index % 7 === 0;
    const missingLanguage = index % 5 === 0;
    return {
      product: {
        ...state.product,
        id: `22222222-2222-2222-2222-${String(number + 100).padStart(12, "0")}`,
        name: `${names[index % names.length]} ${number}`,
        sku: `NK-${String(number).padStart(4, "0")}`,
        brand: "Northwind Equipment",
        attributes: missingFacts ? [] : state.product.attributes,
      },
      missingFacts,
      missingLanguage,
      pendingCount: index % 4 === 0 ? 2 : 0,
      staleContent: !missingLanguage && index % 4 === 1,
    };
  });
}

test("capture the review design with fixture data", async ({ page }, testInfo) => {
  const directory = process.env.PRODUCTHUB_DESIGN_CAPTURE;
  test.skip(!directory || testInfo.project.name !== "desktop", "Opt-in design evidence");
  const state = await mockWorkspace(page);
  await page.emulateMedia({ colorScheme: "light", reducedMotion: "reduce" });
  const capture = async (name) => {
    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({ path: `${directory}/${name}.png`, fullPage: true, animations: "disabled" });
  };
  await page.goto("/");
  await expect(page.getByRole("button", { name: /Acceptance Catalog/ })).toBeVisible();
  await capture("catalogs-1365");
  await page.goto(`/?catalog=${catalogId}`);
  await expect(page.getByRole("button", { name: /Acceptance Bottle/ })).toBeVisible();
  await capture("queue-1365");
  await page.setViewportSize({ width: 900, height: 900 });
  await capture("queue-900");
  await page.setViewportSize({ width: 390, height: 844 });
  await capture("queue-390");
  await page.getByRole("button", { name: /Missing facts/ }).click();
  await expect(page.getByText("No products in this queue")).toBeVisible();
  await capture("queue-empty-390");
  await page.getByRole("button", { name: "Clear filters" }).click();
  await expect(page.getByRole("button", { name: /Acceptance Bottle/ })).toBeVisible();
  await openProduct(page);
  await capture("product-review-390");
  await page.emulateMedia({ colorScheme: "dark", reducedMotion: "reduce" });
  await capture("product-review-dark-390");
  populateQueue(state);
  await page.setViewportSize({ width: 900, height: 900 });
  await page.goto(`/?catalog=${catalogId}`);
  await expect(page.getByText("31 products · Page 1 of 2")).toBeVisible();
  await capture("queue-dense-dark-900");
  await page.emulateMedia({ colorScheme: "light", reducedMotion: "reduce" });
  await capture("queue-dense-900");
  state.role = "Viewer";
  await page.goto(`/?catalog=${catalogId}&language=de`);
  await expect(page.getByRole("heading", { name: "Isolierflasche aus Edelstahl" })).toBeVisible();
  await capture("storefront-de-900");
  state.signedOut = true;
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "Sign in" })).toBeVisible();
  await capture("sign-in-390");
});

test("review tables share type, contain phone overflow and support keyboard controls", async ({ page }) => {
  await mockWorkspace(page);
  await page.setViewportSize({ width: 900, height: 900 });
  await page.goto(`/?catalog=${catalogId}`);
  const frame = page.locator('[data-slot="table-container"][aria-label="Review queue"]');
  const queue = frame.getByRole("table");
  await expect(queue.getByRole("cell", { name: "AX-900" })).toBeVisible();
  const title = await page.getByRole("heading", { name: "Acceptance Catalog", exact: true }).boundingBox();
  const action = await page.getByRole("button", { name: "Add product", exact: true }).boundingBox();
  expect(Math.abs(title.y + title.height / 2 - action.y - action.height / 2)).toBeLessThan(3);
  await expect(queue.getByRole("columnheader", { name: "SKU" })).toHaveCSS("font-size", "12px");
  await expect(queue.getByRole("cell", { name: "AX-900" })).toHaveCSS("font-size", "12px");
  await expect(queue).toHaveCSS("--table-row-height", "2.75rem");

  await page.setViewportSize({ width: 390, height: 844 });
  expect((await page.getByRole("textbox", { name: "Search products…" }).boundingBox()).width).toBeGreaterThan(240);
  await frame.focus();
  await page.keyboard.press("ArrowRight");
  await expect.poll(() => frame.evaluate((region) => region.scrollLeft)).toBeGreaterThan(0);
  await expect(frame).toHaveCSS("outline-width", "2px");
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);

  await page.setViewportSize({ width: 900, height: 900 });
  await openProduct(page);
  const drafts = page.getByRole("region", { name: "Draft history", exact: true }).getByRole("table");
  const titleColumn = drafts.getByRole("columnheader", { name: "Title", exact: true });
  await expect(titleColumn).toHaveCSS("font-size", "12px");
  // Content can wrap across platforms and grow beyond the configured row height.
  await expect(drafts).toHaveCSS("--table-row-height", "2rem");
  await titleColumn.getByRole("button").press("Enter");
  await expect(titleColumn).toHaveAttribute("aria-sort", "ascending");
  const columns = page.getByRole("button", { name: "Columns", exact: true });
  await columns.press("Enter");
  await page.getByRole("menuitemcheckbox", { name: "Version" }).press("Enter");
  await expect(drafts.getByRole("columnheader", { name: "Version" })).toHaveCount(0);
  await expect(columns).toBeFocused();
  await drafts.getByRole("checkbox", { name: "Select Kapazität 750 ml" }).press("Space");
  await expect(page.getByRole("region", { name: "Selected rows actions" })).toContainText("1 selected");
  await expect(page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true })).toBeVisible();
  await drafts.getByRole("button", { name: "Kapazität 750 ml", exact: true }).press("Enter");
  await expect(page.getByRole("heading", { name: "Kapazität 750 ml", exact: true })).toBeVisible();
});

test("queue keeps the server page on refresh and distinguishes an error from an empty filter", async ({ page }) => {
  const state = await mockWorkspace(page);
  populateQueue(state);
  const productsLoaded = page.waitForResponse(
    (response) => new URL(response.url()).pathname === "/api/products" && response.ok(),
  );
  await page.goto(`/?catalog=${catalogId}`);
  await (await productsLoaded).finished();
  const pageTwoLoaded = () => page.waitForResponse((response) => {
    const url = new URL(response.url());
    return url.pathname.endsWith("/review-queue") &&
      url.searchParams.get("page") === "2" && response.ok();
  });
  const next = page.getByRole("button", { name: "Page 2", exact: true });
  await next.click();
  await expect(next).toHaveAttribute("aria-current", "page");
  await expect(page.getByText("31 products · Page 2 of 2")).toBeVisible();
  await Promise.all([
    pageTwoLoaded(),
    page.getByRole("button", { name: "Refresh queue" }).click(),
  ]);
  await expect(page.getByText("31 products · Page 2 of 2")).toBeVisible();
  state.queueError = true;
  await page.getByRole("button", { name: "Refresh queue" }).click();
  await expect(page.getByRole("alert")).toContainText("Could not load the review queue");
  await expect(page.getByText("No products in this queue")).toHaveCount(0);
  state.queueError = false;
  await Promise.all([
    pageTwoLoaded(),
    page.getByRole("button", { name: "Retry", exact: true }).click(),
  ]);
  await expect(page.getByText("31 products · Page 2 of 2")).toBeVisible();
  await page.getByRole("textbox", { name: "Search products…" }).fill("no matching products");
  await expect(page.getByText("No products in this queue")).toBeVisible();
  await expect(page.getByText("0 products · Page 1 of 1")).toBeVisible();
});

test("storefront distinguishes localized loading, published copy and a load error", async ({ page }) => {
  const state = await mockWorkspace(page);
  state.role = "Viewer";
  let release;
  state.storefrontGate = new Promise((resolve) => { release = resolve; });
  await page.goto(`/?catalog=${catalogId}&language=de`);
  await expect(page.getByLabel("Produkte werden geladen…")).toBeVisible();
  await expect(page.getByText("Keine Produkte verfügbar")).toHaveCount(0);
  release();
  await expect(page.getByRole("heading", { name: "Isolierflasche aus Edelstahl" })).toBeVisible();
  await page.getByRole("button", { name: "EN", exact: true }).click();
  await expect(page.getByText("English description missing")).toBeVisible();
  state.storefrontError = true;
  await page.getByRole("button", { name: "DE", exact: true }).click();
  await expect(page.getByRole("alert")).toContainText("Could not load published products");
  await expect(page.getByText("Keine Produkte verfügbar")).toHaveCount(0);
});

test("rendered status text, search boundary and focus ring contrast in light and dark", async ({ page }, testInfo) => {
  const state = await mockWorkspace(page);
  populateQueue(state);
  await page.goto(`/?catalog=${catalogId}`);
  const search = page.getByRole("textbox", { name: "Search products…" });
  await expect(page.getByText("31 products · Page 1 of 2")).toBeVisible();
  await search.focus();
  await expect(search).toHaveCSS("outline-width", "2px");
  for (const colorScheme of ["light", "dark"]) {
    await page.emulateMedia({ colorScheme });
    const measurements = await search.evaluate((input) => {
      function luminance(color) {
        const [red, green, blue] = color.match(/[\d.]+/g).map((value) => {
          const channel = Number(value) / 255;
          return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
        });
        return red * 0.2126 + green * 0.7152 + blue * 0.0722;
      }
      function contrast(first, second) {
        const a = luminance(first), b = luminance(second);
        return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
      }
      const style = getComputedStyle(input);
      const surface = getComputedStyle(document.body).backgroundColor;
      const pairs = [
        ["supporting", contrast(getComputedStyle(document.querySelector(".table-scope")).color, surface), 4.5],
        ["control", contrast(style.borderColor, surface), 3],
        ["focus", contrast(style.outlineColor, surface), 3],
      ];
      for (const tone of ["success", "warning", "unavailable", "stale"]) {
        const badgeStyle = getComputedStyle(document.querySelector(`[data-tone="${tone}"]`));
        pairs.push([tone, contrast(badgeStyle.color, badgeStyle.backgroundColor), 4.5]);
      }
      return pairs;
    });
    for (const [label, ratio, threshold] of measurements) {
      expect(ratio, `${colorScheme} ${label}`).toBeGreaterThanOrEqual(threshold);
    }
    await testInfo.attach(`contrast-${colorScheme}`, {
      body: JSON.stringify(Object.fromEntries(measurements.map(([label, ratio]) => [label, Number(ratio.toFixed(2))]))),
      contentType: "application/json",
    });
  }
});

test("saved version comparison exposes numeric edits and keyboard controls", async ({
  page,
}) => {
  await mockWorkspace(page);
  await openProduct(page);
  const summary = page
    .locator("summary")
    .filter({ hasText: "Compare saved versions" });
  await summary.focus();
  await page.keyboard.press("Enter");
  await page.keyboard.press("Tab");
  await expect(page.getByLabel("Compare against")).toBeFocused();
  await expect(
    page.locator("del").filter({ hasText: "750" }).first(),
  ).toBeVisible();
  await expect(
    page.locator("ins").filter({ hasText: "1000" }).first(),
  ).toBeVisible();
  await expect(page.getByText(/Selected DE version:/)).toContainText(
    "qwen3:8b",
  );
});

test("dirty edits survive a declined navigation and save explicitly", async ({
  page,
}) => {
  await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("button", { name: "Edit", exact: true }).click();
  await page.getByLabel("Title", { exact: true }).fill("Unpublished edit");
  await expect(page.getByText(/Unsaved changes ·/)).toBeVisible();
  await page.getByRole("button", { name: /^English/ }).click();
  const discard = page.getByRole("alertdialog", {
    name: "Discard unsaved changes?",
  });
  await expect(
    discard.getByRole("button", { name: "Keep editing", exact: true }),
  ).toBeFocused();
  await discard
    .getByRole("button", { name: "Keep editing", exact: true })
    .click();
  await expect(page.getByLabel("Title", { exact: true })).toHaveValue(
    "Unpublished edit",
  );
  await page.getByRole("button", { name: "Save changes", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Unpublished edit", exact: true }),
  ).toBeVisible();
});

test("queue filter and review language survive product navigation", async ({
  page,
}) => {
  await mockWorkspace(page);
  await page.goto(`/?catalog=${catalogId}`);
  await page.getByRole("button", { name: /^Pending review/ }).click();
  await page.getByRole("button", { name: /Acceptance Bottle/ }).click();
  await expect(
    page.getByRole("heading", { name: "Acceptance Bottle", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Acceptance Catalog", exact: true })
    .click();
  await expect(
    page.getByRole("button", { name: /^Pending review/ }),
  ).toHaveAttribute("aria-pressed", "true");
});

test("generation reconnects after reload and preserves published content", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  await page
    .getByRole("button", { name: "Generate draft", exact: true })
    .click();
  await expect(
    page.getByRole("button", { name: "Cancel generation", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true }),
  ).toBeVisible();
  await page.reload();
  await expect(
    page.getByRole("heading", { name: "Acceptance Bottle", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Cancel generation", exact: true }),
  ).toBeVisible();
  state.jobs[0] = {
    ...state.jobs[0],
    status: "Succeeded",
    stage: "Ready",
    draftId: pendingId,
  };
  await expect(
    page.getByRole("button", { name: "Cancel generation", exact: true }),
  ).toHaveCount(0);
  expect(state.drafts.find((d) => d.id === currentId).isCurrent).toBe(true);
});

test("document revision controls remove a superseded source from active choices", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  await page
    .getByRole("combobox", { name: "Replacement for old.md", exact: true })
    .selectOption("doc-new");
  await page
    .getByRole("button", { name: "Supersede source", exact: true })
    .click();
  await expect(page.getByText("Superseded", { exact: true })).toBeVisible();
  await expect(
    page.getByRole("combobox", { name: "Replacement for old.md", exact: true }),
  ).toHaveCount(0);
  expect(state.superseded).toBe(true);
});

test("personal generation presets round trip within the browser", async ({
  page,
}) => {
  await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  await page
    .locator("summary")
    .filter({ hasText: "Generation presets" })
    .click();
  await page
    .getByRole("textbox", { name: "New preset name", exact: true })
    .fill("Editorial review");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await page.getByRole("button", { name: "Cancel", exact: true }).click();
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  // Details may remain open because the dialog preserves its tree.
  const preset = page.getByLabel("Apply a preset");
  if (!(await preset.isVisible()))
    await page
      .locator("summary")
      .filter({ hasText: "Generation presets" })
      .click();
  await expect(
    preset.locator("option", { hasText: "Editorial review" }),
  ).toHaveCount(1);
});

test("retrying a lost enqueue response reuses its persisted request identity", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  await openProduct(page);
  state.failNextEnqueue = true;
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  await page
    .getByRole("button", { name: "Generate draft", exact: true })
    .click();
  await expect(
    page.getByRole("dialog").getByText(/Could not confirm submission/),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Generate draft", exact: true })
    .click();
  await expect(
    page.getByRole("button", { name: "Cancel generation", exact: true }),
  ).toBeVisible();
  expect(state.submissions).toHaveLength(2);
  expect(new Set(state.submissions).size).toBe(1);
  expect(state.jobs).toHaveLength(1);
});

test("review layout has no horizontal viewport overflow", async ({ page }) => {
  await mockWorkspace(page);
  await openProduct(page);
  await expect
    .poll(() =>
      page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    )
    .toBe(true);
});

test("deep-link loading uses the shared workspace instead of legacy UI", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  let release;
  state.productGate = new Promise((resolve) => {
    release = resolve;
  });
  await page.goto(`/?catalog=${catalogId}&product=${productId}&language=de`);
  await expect(
    page.getByRole("status").filter({ hasText: "Loading workspace" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", {
      name: "Product Content Operations",
      exact: true,
    }),
  ).toHaveCount(0);
  release();
  await expect(
    page.getByRole("heading", { name: "Acceptance Bottle", exact: true }),
  ).toBeVisible();
});

test("failed attempts appear in model audit even when no draft was created", async ({
  page,
}, testInfo) => {
  const state = await mockWorkspace(page);
  state.drafts = [];
  state.jobs = [
    {
      id: "4d45883b-job",
      productId,
      status: "Failed",
      stage: "Failed",
      errorMessage: "Ollama could not complete the generation request.",
    },
  ];
  state.attempts = [
    {
      id: "4d45883b-job",
      jobId: "4d45883b-job",
      generationId: "failed-generation",
      draftId: null,
      language: "de",
      model: "qwen3:8b",
      retrievalMode: "Graph",
      includeFacts: false,
      requestedTopK: 5,
      status: "Failed",
      stage: "Failed",
      startedAt: "2026-11-04T12:00:00Z",
      completedAt: "2026-11-04T12:00:12Z",
      durationMs: 12000,
      errorCode: "generation-failed",
      errorMessage: "Ollama could not complete the generation request.",
      metadata: {
        provider: "Ollama",
        promptVersion: "product-description-v4",
        correlationId: "failure-trace",
        retrievalStatus: "Succeeded",
        retrievalDurationMs: 200,
        retrievedChunkCount: 1,
        retrievedDocumentCount: 1,
        retrievalSources: [],
      },
    },
  ];
  await page.goto(`/?catalog=${catalogId}&product=${productId}&language=de`);
  await expect(
    page.getByRole("heading", { name: "Acceptance Bottle", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "View model audit", exact: true })
    .click();
  const audit = page.getByRole("region", {
    name: "Generation attempt audit",
    exact: true,
  });
  await expect(audit.getByText("4d45883b", { exact: true })).toBeVisible();
  await expect(
    audit.getByText("Ollama could not complete the generation request.", {
      exact: true,
    }),
  ).toBeVisible();
  await expect(audit.getByText("No draft", { exact: true })).toBeVisible();
  await expect(audit.getByText("Graph", { exact: true })).toBeVisible();
  await audit
    .getByLabel("Audit status", { exact: true })
    .selectOption("failed");
  await expect(audit.getByText("4d45883b", { exact: true })).toBeVisible();
  await audit.locator("summary").filter({ hasText: "Attempt details" }).click();
  await expect(audit.getByText("failure-trace", { exact: true })).toBeVisible();
  await expect(
    audit.getByText("product-description-v4", { exact: true }),
  ).toBeVisible();
  state.auditError = true;
  await audit.getByRole("button", { name: "Refresh audit" }).click();
  await expect(audit.getByRole("alert")).toContainText("Showing results last loaded");
  await expect(audit.getByText("4d45883b", { exact: true })).toBeVisible();
  const directory = process.env.PRODUCTHUB_DESIGN_CAPTURE;
  if (directory && testInfo.project.name === "desktop") {
    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({ path: `${directory}/model-audit-stale-1365.png`, fullPage: true, animations: "disabled" });
  }
  await audit.getByLabel("Audit status", { exact: true }).selectOption("succeeded");
  await expect(audit.getByRole("alert")).toContainText("Could not load model audit");
  await expect(audit.getByText("4d45883b", { exact: true })).toHaveCount(0);
});

test("flagged approval uses a shadcn alert dialog and acknowledges only on explicit approval", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  state.drafts[0].review = {
    version: "claim-review-v2",
    requiresAcknowledgement: true,
    claims: [
      {
        id: "quantity-check",
        field: "title",
        text: "Kapazität 1000 ml",
        status: "Conflict",
        reason: "Capacity differs from the supplied fact.",
        evidence: [],
      },
    ],
  };
  let nativeDialogs = 0;
  page.on("dialog", async (dialog) => {
    nativeDialogs++;
    await dialog.dismiss();
  });
  await openProduct(page);
  const approve = page.getByRole("button", { name: "Approve", exact: true });
  await approve.click();
  const confirmation = page.getByRole("alertdialog", {
    name: "Approve flagged draft?",
  });
  await expect(confirmation).toBeVisible();
  await expect(
    confirmation.getByRole("button", { name: "Keep reviewing", exact: true }),
  ).toBeFocused();
  await confirmation
    .getByRole("button", { name: "Keep reviewing", exact: true })
    .click();
  await expect(confirmation).toBeHidden();
  await expect(approve).toBeFocused();
  expect(state.approvals).toHaveLength(0);
  await approve.click();
  await confirmation
    .getByRole("button", { name: "Acknowledge & approve", exact: true })
    .click();
  await expect.poll(() => state.approvals.length).toBe(1);
  expect(state.approvals[0].acknowledgeWarnings).toBe(true);
  expect(nativeDialogs).toBe(0);
});

test("edit history restores the original as a new pending draft", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("button", { name: "Edit", exact: true }).click();
  await page.getByLabel("Title", { exact: true }).fill("A manual revision");
  await page.getByRole("button", { name: "Save changes", exact: true }).click();
  await page.locator("summary").filter({ hasText: "Edit history" }).click();
  await page.getByLabel("Saved revision", { exact: true }).selectOption("1");
  await page
    .getByRole("button", { name: "Restore as editable copy", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true }),
  ).toBeVisible();
  expect(state.drafts).toHaveLength(3);
  expect(state.drafts[0].sourceDraftId).toBe(pendingId);
  expect(state.drafts[0].isCurrent).toBe(false);
});

test("browser back and forward preserve the catalog and product", async ({
  page,
}) => {
  await mockWorkspace(page);
  await page.goto(`/?catalog=${catalogId}&language=de`);
  await page.getByRole("button", { name: /Acceptance Bottle/ }).click();
  await expect(
    page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true }),
  ).toBeVisible();
  await page.goBack();
  await expect(
    page.getByRole("heading", { name: "Acceptance Catalog", exact: true }),
  ).toBeVisible();
  await page.goForward();
  await expect(
    page.getByRole("heading", { name: "Kapazität 1000 ml", exact: true }),
  ).toBeVisible();
});

test("source facts use labeled rows without viewport overflow", async ({
  page,
}) => {
  await mockWorkspace(page);
  await openProduct(page);
  await page
    .getByRole("button", { name: "Edit source facts", exact: true })
    .click();
  await expect(
    page.getByRole("textbox", { name: "Fact 1 name", exact: true }),
  ).toHaveValue("Capacity");
  await page.getByRole("button", { name: "Add fact", exact: true }).click();
  await page
    .getByRole("textbox", { name: "Fact 2 name", exact: true })
    .fill("Material");
  await page
    .getByRole("textbox", { name: "Fact 2 value", exact: true })
    .fill("Steel");
  await expect
    .poll(() =>
      page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    )
    .toBe(true);
});
test("comparisons capture chosen variants and expose result differences", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  await openProduct(page);
  await page.getByRole("tab", { name: "Comparisons", exact: true }).click();
  await page
    .getByRole("button", { name: "Run comparison", exact: true })
    .click();
  await expect(
    page.getByRole("button", { name: "Compare saved results", exact: true }),
  ).toBeVisible();
  expect(
    state.comparisonSubmissions[0].variants.map(
      (variant) => variant.retrievalMode,
    ),
  ).toEqual(["None", "Advanced"]);
  await page
    .getByRole("button", { name: "Compare saved results", exact: true })
    .click();
  const comparison = page
    .getByRole("tabpanel")
    .locator("summary")
    .filter({ hasText: "Compare saved versions" });
  await comparison.click();
  await expect(
    page
      .getByRole("tabpanel")
      .locator("del")
      .filter({ hasText: "750" })
      .first(),
  ).toBeVisible();
});

test("offline generation readiness prevents an unusable submission", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  state.offline = true;
  await openProduct(page);
  await page.getByRole("button", { name: "Generate", exact: true }).click();
  await expect(
    page.getByRole("dialog").getByText(/Generation service is unavailable/),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Generate draft", exact: true }),
  ).toBeDisabled();
  expect(state.submissions).toHaveLength(0);
});
test("background refresh keeps the version captured when editing began", async ({
  page,
}) => {
  const state = await mockWorkspace(page);
  state.jobs = [
    { id: "background-job", productId, status: "Running", stage: "Generating" },
  ];
  await openProduct(page);
  await page.getByRole("button", { name: "Edit", exact: true }).click();
  await page.getByLabel("Title", { exact: true }).fill("My unsaved edit");
  const before = state.calls.filter((path) =>
    path.endsWith("/draft-workspace"),
  ).length;
  state.drafts[0] = {
    ...state.drafts[0],
    title: "Changed in another session",
    version: 2,
  };
  state.jobs[0] = {
    ...state.jobs[0],
    status: "Succeeded",
    stage: "Ready",
    draftId: currentId,
  };
  await expect
    .poll(
      () =>
        state.calls.filter((path) => path.endsWith("/draft-workspace")).length,
    )
    .toBeGreaterThan(before);
  await page.getByRole("button", { name: "Save changes", exact: true }).click();
  await expect(
    page.getByText(/This draft changed in another session/),
  ).toBeVisible();
  await expect(page.getByLabel("Title", { exact: true })).toHaveValue(
    "My unsaved edit",
  );
  expect(state.drafts[0].title).toBe("Changed in another session");
  await page.getByRole("button", { name: "Reload latest", exact: true }).click();
  await page.getByRole("alertdialog").getByRole("button", { name: "Discard changes", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Changed in another session", exact: true })).toBeVisible();
});
