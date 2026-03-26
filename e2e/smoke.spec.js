const { test, expect } = require("@playwright/test");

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
