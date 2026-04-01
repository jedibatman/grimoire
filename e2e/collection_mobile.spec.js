const { test, expect } = require("@playwright/test");

const { signInWithMagicLink, waitForLiveView } = require("./helpers");

function uniqueEmail(prefix) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 10_000)}@example.com`;
}

test("mobile collection flow exposes single-card and pack contexts without skipping the full form", async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await signInWithMagicLink(page, uniqueEmail("mobile-collection"));

  await page.goto("/cards");
  await waitForLiveView(page);

  await expect
    .poll(async () => page.evaluate(() => document.documentElement.dataset.deviceClass))
    .toBe("mobile");

  await expect(page.locator("#collection-add-contexts")).toContainText("Single-card add");
  await expect(page.locator("#collection-add-contexts")).toContainText("Pack add");

  await page.getByRole("button", { name: "Pack add" }).click();
  await expect(page).toHaveURL(/acquisition_context=pack/);
  await expect(page.locator("#pack-add-context-form")).toBeVisible();
  await expect(page.locator("#pack-add-empty-state")).toContainText("Choose the opened set");

  await page.getByLabel("Opened set").selectOption("M11");
  await expect(page).toHaveURL(/sets\[\]=M11/);

  await page.locator("#catalog-search-form input").fill("lightning bolt");
  await expect(page).toHaveURL(/q=lightning(\+|%20)bolt/);
  await expect(page.locator("#catalog-results article")).toHaveCount(1);

  await page.locator("#catalog-0").click();
  await expect(page.getByRole("link", { name: "Add this pack card" })).toBeVisible();

  await page.getByRole("link", { name: "Add this pack card" }).click();
  await expect(page).toHaveURL(/\/cards\/new\?.*acquisition_context=pack.*catalog_print_id=/);
  await expect(page.locator("#collection-entry-context")).toContainText("Pack add");
  await expect(page.getByLabel("Finish")).toBeVisible();
  await expect(page.getByLabel("Condition")).toBeVisible();
  await expect(page.getByLabel("Quantity")).toBeVisible();
  await expect(page.getByLabel("Quantity")).toHaveValue("1");
  await expect(page.getByLabel("Finish")).toHaveValue("unknown");
  await expect(page.getByLabel("Condition")).toHaveValue("near_mint");

  await page.getByLabel("Finish").selectOption("nonfoil");
  await page.getByLabel("Quantity").fill("2");
  await page.getByLabel("Notes").fill("pack lane");
  await page.getByRole("button", { name: "Save and add another" }).click();

  await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?/);
  await expect(page).toHaveURL(/acquisition_context=pack/);
  await expect(page).toHaveURL(/sets\[\]=M11/);
  await expect(page).not.toHaveURL(/q=/);
  await expect(page.locator("#catalog-search-form input")).toHaveValue("");
  await expect(page.getByLabel("Opened set")).toHaveValue("M11");

  await page.locator("#catalog-search-form input").fill("lightning bolt");
  await expect(page).toHaveURL(/q=lightning(\+|%20)bolt/);
  await page.locator("#catalog-0").click();
  await page.getByRole("link", { name: "Add this pack card" }).click();

  await expect(page).toHaveURL(/\/cards\/new\?.*acquisition_context=pack.*catalog_print_id=/);
  await expect(page.getByLabel("Quantity")).toHaveValue("1");
  await expect(page.getByLabel("Finish")).toHaveValue("unknown");
});
