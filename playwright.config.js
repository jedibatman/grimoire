const { defineConfig } = require("@playwright/test");

const isCI = Boolean(process.env.CI);

module.exports = defineConfig({
  testDir: "./e2e",
  timeout: 30_000,
  expect: {
    timeout: 10_000,
  },
  reporter: isCI ? [["github"], ["html", { open: "never" }]] : [["list"], ["html", { open: "never" }]],
  use: {
    baseURL: "http://127.0.0.1:4000",
    browserName: "chromium",
    trace: "on-first-retry",
  },
  webServer: {
    command: "mix ecto.create && mix ecto.migrate && mix phx.server",
    url: "http://127.0.0.1:4000",
    reuseExistingServer: !isCI,
    timeout: 180_000,
  },
});
