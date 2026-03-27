const { test, expect } = require("@playwright/test");

const { signInWithMagicLink, waitForLiveView } = require("./helpers");

function uniqueEmail(prefix) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 10_000)}@example.com`;
}

test("catalog browse mode loads immediately and continues with infinite scroll", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("browse"));

  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);
  await expect(page.getByRole("heading", { name: "Browse cards" })).toBeVisible();
  await expect(page.getByRole("button", { name: /^Search$/i })).toHaveCount(0);
  await expect(page.getByRole("button", { name: /^Filters/i })).toBeVisible();
  await expect(page.getByRole("link", { name: "Manual add" })).toBeVisible();

  const initialCount = await page.locator("#catalog-results article").count();
  expect(initialCount).toBeGreaterThan(0);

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
});

test("catalog filters narrow concept results and detail view opens an enlarged image modal", async ({
  page,
}) => {
  await signInWithMagicLink(page, uniqueEmail("detail"));

  await page.goto("/catalog/mtg/cards?q=cascading%20cataracts");
  await waitForLiveView(page);
  await expect(page.getByRole("heading", { name: /Results for/i })).toBeVisible();
  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("#catalog-results")).toContainText("Cascading Cataracts");

  await page.getByRole("button", { name: /^Filters/i }).click();
  await page.locator("#catalog-type-option-search input").fill("Land");
  await page
    .locator("#catalog-type-filters label", { hasText: "Land" })
    .locator("input")
    .check();
  await expect(page).toHaveURL(/types\[\]=land/);
  await page.locator("#catalog-set-option-search input").fill("Amonkhet");
  await page.getByRole("checkbox", { name: /^Amonkhet AKH$/ }).check();
  await expect(page).toHaveURL(/sets\[\]=AKH/);

  await expect(page.locator("#catalog-results article")).toHaveCount(1);
  await expect(page.locator("button", { hasText: "Land" })).toBeVisible();
  await expect(page.locator("button", { hasText: "Amonkhet" })).toBeVisible();

  await page.locator("#catalog-0").getByRole("link", { name: "View card" }).click();

  await expect(page.getByRole("heading", { name: "Cascading Cataracts" })).toBeVisible();
  await expect(page.getByText("Oracle text")).toBeVisible();
  await expect(page.getByRole("paragraph").filter({ hasText: "Indestructible" })).toBeVisible();
  await expect(page.locator("span", { hasText: "Indestructible" }).first()).toBeVisible();
  await expect(page.getByText("Oracle ID")).toHaveCount(0);
  await expect(page.locator("img[src*='svgs.scryfall.io/sets']").first()).toBeVisible();
  await expect(page.locator("text=Other printings")).toBeVisible();

  const totalPrintActions = await page.getByRole("link", { name: /Scryfall/i }).count();
  expect(totalPrintActions).toBeGreaterThanOrEqual(10);

  await page.locator("button[phx-click='open_featured_modal']").click();
  await expect(page.locator("#featured-print-modal[open]")).toBeVisible();
  await page.getByRole("button", { name: "Close enlarged image" }).click();
  await expect(page.locator("#featured-print-modal[open]")).toHaveCount(0);

  const addPrintLink = page.getByRole("link", { name: "Add this print" }).first();
  await expect(addPrintLink).toHaveAttribute("href", /\/cards\/new\?catalog_print_id=/);
  await page.goto(await addPrintLink.getAttribute("href"));
  await expect(page).toHaveURL(/\/cards\/new\?catalog_print_id=/);
  await expect(page.getByText("Catalog print")).toBeVisible();
});

test("special prints stay collapsed by default until the viewer expands them", async ({ page }) => {
  await signInWithMagicLink(page, uniqueEmail("special"));

  await page.goto("/catalog/mtg/cards?q=unsummon");
  await waitForLiveView(page);
  await expect(page.getByRole("heading", { name: /Results for/i })).toBeVisible();
  await expect(page.locator("#catalog-results")).toContainText("Unsummon");

  await page.locator("#catalog-0").getByRole("link", { name: "View card" }).click();

  await expect(page.getByText("Art and memorabilia")).toBeVisible();
  await expect(page.locator("details[open]")).toHaveCount(0);

  await page.locator("details summary", { hasText: "Art and memorabilia" }).click();
  await expect(page.locator("details[open]")).toHaveCount(1);
  await expect(page.getByText(/^Collectors' Edition$/)).toBeVisible();
});
