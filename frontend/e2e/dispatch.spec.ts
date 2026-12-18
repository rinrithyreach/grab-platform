import { expect, test } from "@playwright/test";
import { registerByApi, signInInBrowser } from "./helpers";
import { TEST_ADMIN } from "./settings";

test("a nearby driver accepts an offer and operations can locate the ride", async ({ page, context, request, browser }, testInfo) => {
  const driver = await registerByApi(request);
  const passenger = await registerByApi(request);
  const login = await request.post("/backend/api/auth/admin/login", { data: TEST_ADMIN });
  expect(login.ok()).toBeTruthy();
  const onboard = await request.post("/backend/api/drivers", {
    headers: { authorization: "Bearer " + (await login.json()).accessToken },
    data: { userId: driver.id, vehicleType: "Motorcycle", vehiclePlate: driver.phone },
  });
  expect(onboard.status(), await onboard.text()).toBe(201);
  await context.grantPermissions(["geolocation"]);
  await context.setGeolocation({ latitude: 11.561, longitude: 104.92 });
  await signInInBrowser(page, driver);
  await page.goto("/driver");
  const located = page.waitForResponse(r => r.url().endsWith("/driver-jobs/nearby") && r.ok());
  await page.getByRole("button", { name: "Use my location" }).click();
  await located;
  const booked = await request.post("/backend/api/rides", {
    headers: { authorization: "Bearer " + passenger.token },
    data: { pickupLocation: "Royal Palace", destination: "Central Market", pickupLatitude: 11.5637,
      pickupLongitude: 104.9311, destinationLatitude: 11.5696, destinationLongitude: 104.9213 },
  });
  expect(booked.status(), await booked.text()).toBe(201);
  const ride = await booked.json();
  await expect(page.getByRole("timer")).toBeVisible();
  await expect(page.getByRole("button", { name: "Accept offer" })).toBeInViewport();
  await page.getByRole("button", { name: "Accept offer" }).click();
  await expect(page.getByRole("button", { name: "Start ride" })).toBeVisible();
  await expect(page.getByRole("timer")).toHaveCount(0);

  const ops = await browser.newPage({ baseURL: testInfo.project.use.baseURL, viewport: page.viewportSize() });
  try {
    await ops.goto("/admin/login");
    await ops.locator('input[name="email"]').fill(TEST_ADMIN.email);
    await ops.locator('input[name="password"]').fill(TEST_ADMIN.password);
    await ops.getByRole("button", { name: "Sign in to dashboard" }).click();
    await expect(ops.getByRole("heading", { name: "Dashboard overview" })).toBeVisible();
    await ops.goto("/admin?section=live");
    await ops.getByRole("button", { name: /GrabRide/ }).click();
    await expect(ops.getByText("#" + ride.id.slice(0, 8))).toBeVisible();
    await expect(ops.locator(".leaflet-marker-icon").first()).toBeVisible();
    await ops.locator('select[name="traffic"]').selectOption("Busy");
    await ops.getByRole("button", { name: "Apply citywide for 1 hour" }).click();
    await expect(ops.getByText(/Busy traffic/)).toBeVisible();
    await ops.locator(".leaflet-marker-icon").first().click();
    await expect(ops.getByRole("button", { name: "Show all areas" })).toBeVisible();
    await ops.getByRole("button", { name: "Show all areas" }).click();
    await ops.getByRole("checkbox", { name: "Delays & incidents" }).check();
    await expect(ops.getByText("#" + ride.id.slice(0, 8))).not.toBeVisible();
    await ops.getByRole("checkbox", { name: "Delays & incidents" }).uncheck();
    await ops.locator("article").filter({ hasText: ride.id.slice(0, 8) }).getByRole("link").click();
    await expect(ops.getByRole("textbox", { name: "Search Rides" })).toHaveValue(ride.id);
    await expect(ops.getByRole("row").filter({ hasText: "Royal Palace" })).toHaveCount(1);
  } finally { await ops.close(); }
});
