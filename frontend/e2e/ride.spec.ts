import { expect, test } from "@playwright/test";
import { registerByApi, signInInBrowser } from "./helpers";

test("a passenger is told that cancelling before a driver accepts is free, and cancels", async ({ page }) => {
  const customer = await registerByApi(page.request);
  const booked = await page.request.post("/backend/api/rides", {
    headers: { Authorization: `Bearer ${customer.token}` },
    data: {
      pickupLocation: "Royal Palace", destination: "Central Market",
      pickupLatitude: 11.5637, pickupLongitude: 104.9311, destinationLatitude: 11.5696, destinationLongitude: 104.9213,
    },
  });
  expect(booked.status(), await booked.text()).toBe(201);

  await signInInBrowser(page, customer);
  await page.goto("/rides");
  await page.getByRole("button", { name: "Cancel ride" }).first().click();
  const dialog = page.getByRole("dialog", { name: "Cancel this ride?" });
  await expect(dialog).toContainText("No driver has accepted yet, so cancelling is free.");
  await dialog.getByText("Plans changed").click();
  await dialog.getByRole("button", { name: "Cancel ride" }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByText("Cancelled").first()).toBeVisible();
});
