import { expect, test } from "@playwright/test";

// The browser-test API runs with Assistant:Enabled=false, so this checks the on-device fallback on real products.
test("the shopping assistant answers on the device when Claude is off", async ({ page }) => {
  await page.goto("/assistant");
  await expect(page.getByText("On-device AI")).toBeVisible();
  await expect(page.getByText("Your messages stay in this tab.", { exact: false })).toBeVisible();
  // Typing before the page has hydrated would be lost, so retry until the Ask button reacts.
  const ask = page.getByRole("button", { name: /^Ask/ });
  await expect(async () => {
    await page.getByLabel("Ask about products").fill("noodle");
    await expect(ask).toBeEnabled({ timeout: 1000 });
  }).toPass();
  await ask.click();
  await expect(page.getByText("Answered on this device.")).toBeVisible();
  await expect(page.getByRole("heading", { name: /Noodle/ }).first()).toBeVisible();
  await expect(page.getByRole("button", { name: /^Add / }).first()).toBeVisible();
});
