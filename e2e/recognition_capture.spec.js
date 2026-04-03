const fs = require("node:fs");
const path = require("node:path");
const { test, expect, devices } = require("@playwright/test");

const { signInWithMagicLink, waitForLiveView } = require("./helpers");

const fixtures = {
  clear: path.resolve(
    __dirname,
    "../src/test/support/fixtures/recognition/smoke/clear-lightning-bolt.png",
  ),
  glare: path.resolve(
    __dirname,
    "../src/test/support/fixtures/recognition/smoke/glare-lightning-bolt.png",
  ),
};

function uniqueEmail(prefix) {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 10_000)}@example.com`;
}

function expectFixtureExists(fixturePath) {
  expect(
    fs.existsSync(fixturePath),
    `Expected recognition fixture to exist at ${fixturePath}`,
  ).toBeTruthy();
}

async function expectMobileContext(page) {
  await expect
    .poll(async () => page.evaluate(() => document.documentElement.dataset.deviceClass))
    .toBe("mobile");

  const mobileReport = await page.evaluate(() => ({
    userAgent: navigator.userAgent,
    maxTouchPoints: navigator.maxTouchPoints,
    innerWidth: window.innerWidth,
    coarsePointer: window.matchMedia("(pointer: coarse)").matches,
  }));

  expect(mobileReport.userAgent).toMatch(/Android/i);
  expect(mobileReport.maxTouchPoints).toBeGreaterThan(0);
  expect(mobileReport.coarsePointer).toBeTruthy();
  expect(mobileReport.innerWidth).toBeLessThanOrEqual(412);
}

async function openRecognitionPanel(page, email) {
  await signInWithMagicLink(page, email);
  await page.goto("/catalog/mtg/cards");
  await waitForLiveView(page);
  await expectMobileContext(page);

  const recognitionPanel = page.locator("#catalog-recognition-panel");

  await expect(recognitionPanel).toBeVisible();
  await expect(recognitionPanel).toContainText("Stage one card photo");
  await expect(recognitionPanel).toContainText(
    "Preview only. Nothing is saved, and recognition does not run until you explicitly continue.",
  );

  return recognitionPanel;
}

async function uploadRecognitionFixture(page, recognitionPanel, fixturePath) {
  expectFixtureExists(fixturePath);

  await page.getByLabel("Card photo").setInputFiles(fixturePath);

  await expect
    .poll(async () => recognitionPanel.getAttribute("data-recognition-upload-state"), {
      timeout: 15_000,
      message: "Expected the recognition panel upload state to become staged.",
    })
    .toBe("staged");

  await expect(recognitionPanel).toContainText("Recognition photo staged");
  await expect(recognitionPanel).toContainText("Upload progress: 100%");
}

async function expectCoachingState(recognitionPanel, expectedState, expectedHeading, expectedText) {
  await expect
    .poll(async () => recognitionPanel.getAttribute("data-recognition-coaching-state"), {
      timeout: 15_000,
      message: `Expected browser coaching state ${expectedState} before submit.`,
    })
    .toBe(expectedState);

  const coaching = recognitionPanel.locator("#catalog-recognition-coaching");

  await expect(coaching).toContainText(expectedHeading);
  await expect(coaching).toContainText(expectedText);
}

test.use({
  ...devices["Pixel 7"],
  screenshot: "only-on-failure",
});

test("mobile capture coaching shows a ready preview before the existing confirmation redirect", async ({
  page,
}) => {
  const recognitionPanel = await openRecognitionPanel(page, uniqueEmail("recognition-capture-ready"));

  await uploadRecognitionFixture(page, recognitionPanel, fixtures.clear);

  await expectCoachingState(
    recognitionPanel,
    "ready",
    "This photo looks ready for recognition",
    "Recognition still waits for your explicit submit.",
  );

  await page.getByRole("button", { name: "Recognize staged photo" }).click();

  await expect(page).toHaveURL(/\/catalog\/mtg\/cards\/[0-9a-f-]+/);
  await waitForLiveView(page);

  await expect(page.getByText("Recognized Lightning Bolt. Confirm the exact print before saving.")).toBeVisible();
  await expect(page.getByRole("heading", { level: 1, name: "Lightning Bolt" })).toBeVisible();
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

test("mobile capture coaching shows retake guidance before the existing no-match fallback", async ({
  page,
}) => {
  const recognitionPanel = await openRecognitionPanel(page, uniqueEmail("recognition-capture-retake"));

  await uploadRecognitionFixture(page, recognitionPanel, fixtures.glare);

  await expectCoachingState(
    recognitionPanel,
    "quality_risk",
    "Retake recommended before recognition",
    "Retake in softer light so glare does not wash out the card face.",
  );

  await page.getByRole("button", { name: "Recognize staged photo" }).click();

  await waitForLiveView(page);
  await expect(page).toHaveURL(/\/catalog\/mtg\/cards(?:\?|$)/);
  await expect(page.locator("#catalog-recognition-feedback")).toHaveAttribute(
    "data-recognition-feedback-state",
    "no_match",
  );
  await expect(page.locator("#catalog-recognition-feedback")).toContainText(
    "Recognition needs a clearer photo",
  );
  await expect(page.locator("#catalog-recognition-feedback")).toContainText(
    "Retry with a brighter, glare-free photo that fills the frame.",
  );
  await expect(page.getByRole("link", { name: "Search for Lightning Bolt" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Recognize staged photo" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Browse cards" })).toBeVisible();
});
