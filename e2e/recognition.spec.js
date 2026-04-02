const fs = require("node:fs");
const path = require("node:path");
const { test, expect } = require("@playwright/test");

const { signInWithMagicLink, waitForLiveView } = require("./helpers");

const recognitionFixturePath = path.resolve(
  __dirname,
  "../src/test/support/fixtures/recognition/smoke/clear-lightning-bolt.png",
);

function uniqueEmail(prefix) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 10_000)}@example.com`;
}

test.use({ screenshot: "only-on-failure" });

test("docker-backed recognition upload redirects to explicit print confirmation", async ({ page }) => {
  expect(fs.existsSync(recognitionFixturePath)).toBeTruthy();

  await signInWithMagicLink(page, uniqueEmail("recognition"));

  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);

  const recognitionPanel = page.locator("#catalog-recognition-panel");

  await expect(recognitionPanel).toBeVisible();
  await expect(recognitionPanel).toContainText("Stage one card photo");
  await expect(recognitionPanel).toContainText(
    "Preview only. Nothing is saved, and recognition does not run until you explicitly continue.",
  );

  const [fileChooser] = await Promise.all([
    page.waitForEvent("filechooser"),
    page.getByRole("button", { name: "Card photo" }).click(),
  ]);

  await fileChooser.setFiles(recognitionFixturePath);

  await expect
    .poll(async () => recognitionPanel.getAttribute("data-recognition-upload-state"), { timeout: 15_000 })
    .toBe("staged");

  await expect(recognitionPanel).toContainText("Recognition photo staged");
  await expect(recognitionPanel).toContainText("Upload progress: 100%");

  await page.getByRole("button", { name: "Recognize staged photo" }).click();

  await expect(page).toHaveURL(/\/catalog\/mtg\/cards\/[0-9a-f-]+/);
  await waitForLiveView(page);

  await expect(page.getByText("Recognized Lightning Bolt. Confirm the exact print before saving.")).toBeVisible();
  await expect(page.getByRole("heading", { name: "Lightning Bolt" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Add this print" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Add this print" })).toHaveAttribute(
    "href",
    /\/cards\/new\?catalog_print_id=/,
  );
  await expect(page.locator("#oracle-prints-panel")).toContainText("Prints");

  await expect(page).not.toHaveURL(/\/cards\/new(?:\?|$)/);
  await expect(page.getByLabel("Finish")).toHaveCount(0);
  await expect(page.getByLabel("Quantity")).toHaveCount(0);
});
