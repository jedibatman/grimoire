const { test, expect } = require("@playwright/test");

const { signInWithMagicLink, waitForLiveView } = require("./helpers");

function uniqueEmail(prefix) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 10_000)}@example.com`;
}

test("catalog browse mode stays readable on desktop and continues with infinite scroll", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("browse"));

  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);

  await expect(page.getByRole("heading", { name: "Browse cards" })).toBeVisible();
  await expect(page.getByRole("button", { name: /^Search$/i })).toHaveCount(0);
  await expect(page.getByRole("button", { name: /^Filters/i })).toBeVisible();
  await expect(page.getByRole("link", { name: "Manual add" })).toBeVisible();
  await expect(page.getByText("View card")).toHaveCount(0);

  const searchWidthReport = await page.locator("#catalog-search-form input").evaluate((input) => {
    const toolbar = input.closest("section")?.getBoundingClientRect().width ?? 0;
    const width = input.getBoundingClientRect().width;
    return { width, toolbar };
  });

  expect(searchWidthReport.width).toBeGreaterThan(searchWidthReport.toolbar * 0.45);

  const initialCount = await page.locator("#catalog-results article").count();
  expect(initialCount).toBeGreaterThan(0);

  const columnCount = await page.locator("#catalog-results").evaluate((grid) => {
    return getComputedStyle(grid).gridTemplateColumns.split(" ").filter(Boolean).length;
  });

  expect(columnCount).toBeGreaterThanOrEqual(3);

  const overflowReport = await page.locator("#catalog-results article").evaluateAll((cards) =>
    cards.slice(0, 6).map((card) => {
      const descendants = [card, ...card.querySelectorAll("*")];

      return descendants.some(
        (element) =>
          element.scrollWidth > element.clientWidth + 1 &&
          element.clientWidth > 0 &&
          (element.textContent || "").trim().length > 0,
      );
    }),
  );

  expect(overflowReport.some(Boolean)).toBeFalsy();

  await expect(page.locator("#catalog-results article img").first()).toHaveAttribute("src", /\/normal\//);

  const footerHeights = await page.locator("#catalog-results .catalog-card-footer").evaluateAll((footers) =>
    footers.slice(0, 8).map((footer) => Math.round(footer.getBoundingClientRect().height)),
  );

  expect(new Set(footerHeights).size).toBe(1);

  await expect(page.locator("#catalog-results img[src*='card-symbols']").first()).toBeVisible();

  const header = page.locator("#site-header");
  const headerTopBefore = await header.evaluate((element) =>
    Math.round(element.getBoundingClientRect().top),
  );

  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));

  await expect
    .poll(async () => page.locator("#catalog-results article").count())
    .toBeGreaterThan(initialCount);

  const headerTopAfter = await header.evaluate((element) =>
    Math.round(element.getBoundingClientRect().top),
  );

  expect(headerTopBefore).toBe(0);
  expect(headerTopAfter).toBe(0);

  await page.locator("#catalog-0").click();
  await expect(page).toHaveURL(/\/catalog\/mtg\/cards\//);
  await expect(page.locator("button[phx-click='open_featured_modal']")).toBeVisible();
});

test("rarity filters toggle on and off without errors", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("rarity"));

  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);

  await page.getByRole("button", { name: /^Filters/i }).click();
  await expect(page.locator("#catalog-filter-panel")).toBeVisible();

  await page.locator("#catalog-rarity-filters").getByRole("button", { name: "Common", exact: true }).click();
  await expect(page).toHaveURL(/rarities\[\]=common/);

  await page.locator("#catalog-rarity-filters").getByRole("button", { name: "Common", exact: true }).click();
  await expect(page).not.toHaveURL(/rarities\[\]=common/);
});

test("catalog filters stay in an overlay and Oracle detail shows gameplay-focused metadata", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("detail"));

  await page.goto("/catalog/mtg/cards?q=cascading%20cataracts");
  await waitForLiveView(page);
  await expect(page.locator("#catalog-results article")).toHaveCount(1);

  await page.getByRole("button", { name: /^Filters/i }).click();
  await expect(page.locator("#catalog-filter-panel")).toBeVisible();

  await page.locator("#catalog-type-option-search input").fill("Land");
  await page.locator("#catalog-type-filters label", { hasText: "Land" }).locator("input").check();
  await page.locator("#catalog-set-option-search input").fill("Amonkhet");
  await page.getByRole("checkbox", { name: "Amonkhet AKH" }).check();

  await expect(page).toHaveURL(/types\[\]=land/);
  await expect(page).toHaveURL(/sets\[\]=AKH/);
  await expect(page.getByRole("link", { name: "Land" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Amonkhet" })).toBeVisible();

  await page.keyboard.press("Escape");
  await expect(page.locator("#catalog-filter-panel")).toHaveCount(0);

  await page.locator("#catalog-0").click();

  await expect(page.getByRole("heading", { name: "Cascading Cataracts" })).toBeVisible();
  await expect(page.getByText("Oracle text")).toBeVisible();
  await expect(page.locator("#oracle-keywords-panel span", { hasText: "Indestructible" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Colors" })).toBeVisible();
  await expect(page.getByText("Oracle card", { exact: true })).toHaveCount(0);
  await expect(page.getByText("Oracle ID")).toHaveCount(0);
  await expect(page.locator("#oracle-featured-panel").getByText("Print", { exact: true })).toBeVisible();
  await expect(page.getByText("Mana value")).toHaveCount(0);
  await expect(page.locator("img[src*='svgs.scryfall.io/sets']").first()).toBeVisible();
  await expect(page.locator("details[open]")).toHaveCount(0);
  await expect(page.locator("#oracle-rules-panel")).not.toContainText("{T}");
  await expect(page.locator("#oracle-legality-panel [data-legality-row]")).toHaveCount(13);
  await expect(page.locator("#oracle-legality-panel")).toContainText("Commander");
  await expect(page.locator("#oracle-legality-panel")).toContainText("Oathbreaker");
  const oathbreakerOverflow = await page
    .locator("#oracle-legality-panel [data-legality-row]", { hasText: "Oathbreaker" })
    .locator("th")
    .first()
    .evaluate((cell) => cell.scrollWidth > cell.clientWidth + 1);
  expect(oathbreakerOverflow).toBeFalsy();
  await expect(page.getByRole("link", { name: /Scryfall/i })).toHaveCount(0);
  await expect(page.locator("a.catalog-print-row")).toHaveCount(10);
  await expect(page.getByText("Standard-family")).toHaveCount(0);

  const panelHeights = await page.evaluate(() => {
    const ids = ["oracle-featured-panel", "oracle-details-panel", "oracle-legality-panel"];
    return ids.map((id) => {
      const el = document.getElementById(id);
      return el ? Math.round(el.getBoundingClientRect().height) : 0;
    });
  });
  expect(Math.max(...panelHeights) - Math.min(...panelHeights)).toBeLessThanOrEqual(2);

  const featuredButton = page.locator("button[phx-click='open_featured_modal']");
  await featuredButton.click();
  await expect(page.locator("#featured-print-modal")).toBeVisible();

  const centered = await page.locator("#featured-print-modal-panel").evaluate((panel) => {
    const rect = panel.getBoundingClientRect();
    return {
      centerX: rect.left + rect.width / 2,
      centerY: rect.top + rect.height / 2,
      viewportX: window.innerWidth / 2,
      viewportY: window.innerHeight / 2,
    };
  });

  expect(Math.abs(centered.centerX - centered.viewportX)).toBeLessThan(40);
  expect(Math.abs(centered.centerY - centered.viewportY)).toBeLessThan(40);

  await page.locator("#featured-print-modal-panel").getByRole("button", { name: "Close enlarged image" }).click();
  await expect(page.locator("#featured-print-modal")).toHaveCount(0);

  await featuredButton.click();
  await expect(page.locator("#featured-print-modal")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.locator("#featured-print-modal")).toHaveCount(0);
});

test("print rows navigate to dedicated print detail and keep the add-print action there", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("print-detail"));

  await page.goto("/catalog/mtg/cards?q=lightning%20bolt");
  await waitForLiveView(page);
  await expect(page.locator("#catalog-results article")).toHaveCount(1);

  await page.locator("#catalog-0").click();
  await expect(page.getByRole("heading", { name: "Lightning Bolt" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Add this print" })).toBeVisible();

  await page.getByRole("link", { name: "Add this print" }).click();
  await expect(page).toHaveURL(/\/cards\/new\?catalog_print_id=/);
  await expect(page.getByText("Catalog print")).toBeVisible();
  await expect(page.getByLabel("Finish")).toBeVisible();
  await expect(page.getByLabel("Condition")).toBeVisible();
  await expect(page.getByLabel("Quantity")).toBeVisible();
  await expect(page.getByLabel("Notes")).toBeVisible();
});

test("print detail keeps market prices visible before add-this-print opens the full form", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("print-price"));

  await page.goto("/catalog/mtg/cards?q=lightning%20bolt");
  await waitForLiveView(page);
  await expect(page.locator("#catalog-results article")).toHaveCount(1);

  await page.locator("#catalog-0").click();
  await expect(page.getByRole("heading", { name: "Lightning Bolt" })).toBeVisible();

  await page.locator("a.catalog-print-row", { hasText: "Magic 2011" }).click();

  await expect(page).toHaveURL(/\/catalog\/mtg\/prints\//);
  await expect(page.locator("#oracle-featured-panel").getByText("Print", { exact: true })).toBeVisible();
  await expect(page.getByRole("link", { name: "Add this print" })).toBeVisible();
  await expect(page.locator("#oracle-prices-panel")).toContainText("Market prices");
  await expect(page.locator("a.catalog-print-row", { hasText: "Magic 2011" })).toHaveAttribute(
    "data-selected",
    "true",
  );
  await expect(page.locator("a.catalog-print-row").filter({ hasText: "Jumpstart" }).first()).toBeVisible();

  await page.getByRole("link", { name: "Add this print" }).click();
  await expect(page).toHaveURL(/\/cards\/new\?catalog_print_id=/);
  await expect(page.getByText("Catalog print")).toBeVisible();
  await expect(page.getByLabel("Finish")).toBeVisible();
  await expect(page.getByLabel("Condition")).toBeVisible();
  await expect(page.getByLabel("Quantity")).toBeVisible();
  await expect(page.getByLabel("Notes")).toBeVisible();
});

test("unreleased cards stay visible as previews and do not show the released-card legality table", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("preview"));

  await page.goto("/catalog/mtg/cards?q=doom%20reigns%20supreme");
  await waitForLiveView(page);

  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("#catalog-results")).toContainText("Preview");

  await page.locator("#catalog-0").click();

  await expect(page.getByRole("heading", { name: "Doom Reigns Supreme" })).toBeVisible();
  await expect(page.locator("#oracle-release-badge")).toContainText("Preview");
  await expect(page.locator("#oracle-legality-panel")).toHaveCount(0);
  await expect(page.locator("#oracle-release-panel")).toBeVisible();
});

test("multi-face Oracle detail switches faces and keeps the modal in sync", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("faces"));

  await page.goto("/catalog/mtg/cards?q=delver%20of%20secrets");
  await waitForLiveView(page);

  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("#catalog-0 img[alt*='Delver of Secrets']")).toBeVisible();
  await expect(page.locator("#catalog-0")).toContainText("2 faces");

  await page.locator("#catalog-0").click();

  await expect(page.getByRole("heading", { name: "Delver of Secrets // Insectile Aberration" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Insectile Aberration" })).toBeVisible();

  await page.getByRole("button", { name: "Insectile Aberration" }).click();
  await expect(page.getByText("Creature — Human Insect")).toBeVisible();
  await expect(page.locator("#oracle-keywords-panel span", { hasText: "Flying" })).toBeVisible();

  const detailImage = page.locator("button[phx-click='open_featured_modal'] img").first();
  await expect(detailImage).toHaveAttribute("src", /\/back\//);

  await page.locator("button[phx-click='open_featured_modal']").click();
  await expect(page.locator("#featured-print-modal")).toBeVisible();
  await expect(page.locator("#featured-print-modal-image")).toHaveAttribute("src", /\/back\//);
  await page.keyboard.press("Escape");
  await expect(page.locator("#featured-print-modal")).toHaveCount(0);
});

test("special prints stay collapsed by default until the viewer expands them", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("special"));

  await page.goto("/catalog/mtg/cards?q=unsummon");
  await waitForLiveView(page);
  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("#catalog-0 img[alt*='Unsummon']")).toBeVisible();

  await page.locator("#catalog-0").click();

  await expect(page.getByText("Art and memorabilia")).toBeVisible();
  await expect(page.locator("details[open]")).toHaveCount(0);

  await page.locator("details summary", { hasText: "Art and memorabilia" }).click();
  const specialPrints = page.locator("details[open]");
  await expect(specialPrints).toHaveCount(1);
  await expect(specialPrints.locator("a.catalog-print-row", { hasText: "Collectors' Edition" })).toBeVisible();
});

test("print rows show hover preview and action affordances stay readable", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("prints"));

  await page.goto("/catalog/mtg/cards?q=cascading%20cataracts");
  await expect(page.locator("#catalog-0")).toBeVisible();
  await page.locator("#catalog-0").click();

  const firstPrint = page.locator(".catalog-print-row").first();
  await expect(firstPrint.locator("img[alt*='preview']")).toHaveCount(1);
  await expect(firstPrint.locator(".catalog-print-preview")).toBeHidden();
  await firstPrint.hover();

  await expect(firstPrint.locator(".catalog-print-preview")).toBeVisible();
  await expect(firstPrint).toHaveAttribute("href", /\/catalog\/mtg\/prints\//);
});

test("variation families render nested rows and variation detail shows the generic note", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("variations"));

  await page.goto("/catalog/mtg/cards?q=diplomatic%20relations");
  await waitForLiveView(page);

  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await page.locator("#catalog-0").click();

  await expect(page.getByRole("heading", { name: "Diplomatic Relations" })).toBeVisible();
  await expect(page.locator("#oracle-prints-panel")).toContainText("Prints");
  await expect(page.locator("#oracle-prints-panel")).toContainText("Variant");
  await expect(page.locator("a.catalog-print-row", { hasText: "177†" })).toBeVisible();

  await page.locator("a.catalog-print-row", { hasText: "177†" }).click();

  await expect(page).toHaveURL(/\/catalog\/mtg\/prints\/143e5853-9a31-4c8d-b21d-5ef120eb6952/);
  await expect(page.locator("a.catalog-print-row[data-selected='true']", { hasText: "177†" })).toBeVisible();
  await expect(page.locator("a.catalog-print-row[data-related='true']", { hasText: "177" })).toBeVisible();
  await expect(page.getByText("This print is a variant of another local print.")).toBeVisible();
});

test("filter chips can be removed and clear filters resets the search state", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("chips"));

  await page.goto("/catalog/mtg/cards?q=lightning&sets[]=M11&rarities[]=common");
  await waitForLiveView(page);

  await expect(page.getByRole("link", { name: "Magic 2011" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Common" })).toBeVisible();

  await page.getByRole("link", { name: "Magic 2011" }).click();
  await expect(page).not.toHaveURL(/sets\[\]=M11/);

  await page.getByRole("link", { name: /Clear filters/i }).first().click();
  await expect(page).not.toHaveURL(/rarities\[\]=common/);
});

test("catalog search shows a visible loading state while results refresh", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("loading"));

  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);

  await page.evaluate(() => window.liveSocket.enableLatencySim(450));
  await page.locator("#catalog-search-form input").fill("lightning");

  await expect(page.locator(".catalog-results-loading")).toBeVisible();
  await expect(page).toHaveURL(/q=lightning/);
  await page.evaluate(() => window.liveSocket.disableLatencySim());
});
