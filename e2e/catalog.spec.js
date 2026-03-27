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

  const overflowReport = await page.locator("#catalog-results article").evaluateAll((cards) =>
    cards.slice(0, 6).map((card) => {
      const descendants = [card, ...card.querySelectorAll("*")];

      return descendants.some(
        (element) => element.scrollWidth > element.clientWidth + 1 && element.clientWidth > 0,
      );
    }),
  );

  expect(overflowReport.some(Boolean)).toBeFalsy();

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
  await expect(page.getByRole("button", { name: "Land" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Amonkhet" })).toBeVisible();

  await page.keyboard.press("Escape");
  await expect(page.locator("#catalog-filter-panel")).toHaveCount(0);

  await page.locator("#catalog-0").click();

  await expect(page.getByRole("heading", { name: "Cascading Cataracts" })).toBeVisible();
  await expect(page.getByText("Oracle text")).toBeVisible();
  await expect(page.locator("#oracle-keywords-panel span", { hasText: "Indestructible" })).toBeVisible();
  await expect(page.getByText("Oracle ID")).toHaveCount(0);
  await expect(page.getByText("Featured gameplay print")).toBeVisible();
  await expect(page.getByText("Mana value")).toHaveCount(0);
  await expect(page.locator("img[src*='svgs.scryfall.io/sets']").first()).toBeVisible();
  await expect(page.locator("details[open]")).toHaveCount(0);
  await expect(page.locator("#oracle-rules-panel")).not.toContainText("{T}");

  const totalPrintActions = await page.getByRole("link", { name: /Scryfall/i }).count();
  expect(totalPrintActions).toBeGreaterThanOrEqual(10);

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

test("multi-face Oracle detail switches faces and keeps the modal in sync", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("faces"));

  await page.goto("/catalog/mtg/cards?q=delver%20of%20secrets");
  await waitForLiveView(page);

  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("#catalog-results")).toContainText("Delver of Secrets // Insectile Aberration");
  await expect(page.locator("#catalog-results")).toContainText("2 faces");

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
  await expect(page.locator("#catalog-results")).toContainText("Unsummon");

  await page.locator("#catalog-0").click();

  await expect(page.getByText("Art and memorabilia")).toBeVisible();
  await expect(page.locator("details[open]")).toHaveCount(0);

  await page.locator("details summary", { hasText: "Art and memorabilia" }).click();
  await expect(page.locator("details[open]")).toHaveCount(1);
  await expect(page.getByText(/^Collectors' Edition$/)).toBeVisible();
});

test("print rows show hover preview and action affordances stay readable", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("prints"));

  await page.goto("/catalog/mtg/cards?q=cascading%20cataracts");
  await expect(page.locator("#catalog-0")).toBeVisible();
  await page.locator("#catalog-0").click();

  const firstPrint = page.locator(".catalog-print-row").first();
  await firstPrint.hover();

  await expect(firstPrint.locator(".catalog-print-preview")).toBeVisible();
  await expect(firstPrint.getByRole("link", { name: "Add this print" })).toBeVisible();
});
