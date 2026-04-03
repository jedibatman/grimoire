const { execFileSync } = require("node:child_process");
const path = require("node:path");
const { expect } = require("@playwright/test");

const baseURL = process.env.PLAYWRIGHT_BASE_URL || "http://127.0.0.1:4000";
const repoRoot = path.resolve(__dirname, "..");
const recognitionFixtureCatalogFiles = {
  cards: path.join(repoRoot, "src/test/support/fixtures/files/default_cards_fixture.json"),
  sets: path.join(repoRoot, "src/test/support/fixtures/files/sets_fixture.json"),
};

let recognitionFixtureCatalogPrepared = false;

async function waitForLiveView(page) {
  await expect
    .poll(async () => {
      try {
        return await page.evaluate(() => {
          const liveSocketConnected = Boolean(window.liveSocket && window.liveSocket.isConnected());
          const mainView = document.querySelector("[data-phx-main]");

          return (
            liveSocketConnected &&
            Boolean(mainView) &&
            mainView.classList.contains("phx-connected") &&
            Boolean(mainView.getAttribute("data-phx-root-id"))
          );
        });
      } catch (_error) {
        return false;
      }
    },
      { timeout: 30_000, intervals: [250, 500, 1_000, 1_500, 2_000] },
    )
    .toBe(true);
}

function rewriteToBaseURL(href) {
  const requested = new URL(href, baseURL);
  const target = new URL(baseURL);

  requested.protocol = target.protocol;
  requested.host = target.host;

  return requested.toString();
}

async function clearMailbox(page) {
  await page.goto("/dev/mailbox");

  const clearButton = page.getByRole("button", { name: /Empty mailbox/i });
  if (await clearButton.isVisible().catch(() => false)) {
    await clearButton.click();
  }

  await expect(page.getByText(/0 message\(s\)/i)).toBeVisible();
}

async function requestMagicLink(page, email) {
  await page.goto("/users/log-in");
  await waitForLiveView(page);
  await page.getByLabel("Email").fill(email);
  await page.locator("#login_form_magic").evaluate((form) => form.requestSubmit());
}

async function openMagicLinkFromMailbox(page, email) {
  let link = null;

  await expect
    .poll(
      async () => {
        await page.goto("/dev/mailbox");

        const toField = page.locator("#email-details__to");
        const messageLink = page.locator("#text-body-content a[href*='/users/log-in/']").first();

        if ((await toField.count()) > 0 && (await messageLink.count()) > 0) {
          const toText = await toField.textContent();

          if (toText?.includes(email)) {
            link = messageLink;
            return "ready";
          }
        }

        return "waiting";
      },
      { timeout: 20_000, intervals: [250, 500, 750, 1_000] },
    )
    .toBe("ready");

  const href = await link.getAttribute("href");
  if (!href) {
    throw new Error("Expected a magic-link URL in the mailbox preview.");
  }

  await page.goto(rewriteToBaseURL(href));
  await waitForLiveView(page);
}

async function signInWithMagicLink(page, email) {
  await clearMailbox(page);
  await requestMagicLink(page, email);
  await openMagicLinkFromMailbox(page, email);

  const formId = (await page.locator("#confirmation_form").count()) > 0 ? "#confirmation_form" : "#login_form";
  await page.locator(formId).evaluate((form) => form.requestSubmit());
  await expect(page.locator("#site-header-actions")).toContainText(email, { timeout: 15_000 });
}

module.exports = {
  clearMailbox,
  requestMagicLink,
  openMagicLinkFromMailbox,
  signInWithMagicLink,
  waitForLiveView,
};
