const { test, expect } = require("@playwright/test");

test("home page uses the Grimoire shell instead of the Phoenix scaffold", async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 960 });
  await page.goto("/");

  await expect(page.getByRole("link", { name: /Grimoire/i })).toBeVisible();
  await expect(page.getByText("Get Started")).toHaveCount(0);
  await expect(page.getByText("Phoenix Framework")).toHaveCount(0);

  const shellWidth = await page.locator("main > div").evaluate((element) => {
    return Math.round(element.getBoundingClientRect().width);
  });

  expect(shellWidth).toBeGreaterThan(1100);

  await page.screenshot({ path: "test-results/home-page.png", fullPage: true });
});

test("home page serves the compiled stylesheet", async ({ page }) => {
  const stylesheetResponse = page.waitForResponse((response) => {
    return response.url().endsWith("/assets/css/app.css");
  });

  await page.goto("/");

  const response = await stylesheetResponse;
  expect(response.status()).toBe(200);
  expect(await response.text()).toContain(":root");
});

test("swagger docs load the rendered OpenAPI definition", async ({ page }) => {
  const openApiResponse = page.waitForResponse((response) => {
    return response.url().endsWith("/api/openapi");
  });

  await page.goto("/api/docs");

  const response = await openApiResponse;
  expect(response.status()).toBe(200);

  const spec = await response.json();
  expect(spec.info.title).toBe("Grimoire API");

  await expect(page.locator("#swagger-ui")).toContainText("/api/v1/cards");
});

test("system theme follows the OS preference and explicit toggles remain readable", async ({
  page,
}) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/");

  await expect(page.locator("html")).toHaveAttribute("data-theme-preference", "system");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");

  await page.getByRole("button", { name: "Use light theme" }).click();
  await expect(page.locator("html")).toHaveAttribute("data-theme-preference", "light");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");

  await page.getByRole("button", { name: "Use system theme" }).click();
  await expect(page.locator("html")).toHaveAttribute("data-theme-preference", "system");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
});
