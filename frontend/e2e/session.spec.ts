import { expect, test } from "@playwright/test";
import { registerInBrowser } from "./helpers";

// The access token lives in memory only; the HttpOnly refresh cookie (rotated on each use) brings the session back.
test("a new customer stays signed in after a reload and in a new tab", async ({ page, context }) => {
  await registerInBrowser(page);
  await page.goto("/profile");
  const safety = page.getByRole("heading", { name: "Emergency contact" });
  await expect(safety).toBeVisible();

  await page.reload();
  await expect(safety).toBeVisible();

  const second = await context.newPage();
  await second.goto("/profile");
  await expect(second.getByRole("heading", { name: "Emergency contact" })).toBeVisible();
  const cookies = await context.cookies();
  const refresh = cookies.find((c) => c.name.startsWith("grab_rt_"));
  expect(refresh?.httpOnly).toBe(true);
});
