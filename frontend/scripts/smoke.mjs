import assert from "node:assert/strict";
import { loadLib } from "../tests/load-lib.mjs";

// HTTP verification only. Run a production server first; this does not drive a browser.
const base = process.env.SMOKE_BASE_URL ?? "http://localhost:3000";
const proxy = await fetch(new URL("/backend/api/sync/status", base));
assert.equal(proxy.status, 200, "Frontend proxy reaches the shared API/database");
assert.match((await proxy.json()).storageId, /^[0-9a-f-]{36}$/i);
assert.equal((await fetch(new URL("/backend/api/account-data", base))).status, 401, "Private snapshots require sign-in through the proxy");
assert.equal((await fetch(new URL("/backend/api/deliveries/mine", base))).status, 401, "Parcel history requires sign-in");
const deliveryQuote = await fetch(new URL("/backend/api/deliveries/quote", base), {
  method: "POST", headers: { "content-type": "application/json" },
  body: JSON.stringify({ pickupAddress: "University of Phnom Penh", pickupLatitude: 11.56, pickupLongitude: 104.92,
    stops: [{ address: "Central Market, Phnom Penh", latitude: 11.57, longitude: 104.93,
      parcelSize: "Small", weightKg: 2 }] }),
});
assert.equal(deliveryQuote.status, 200, "Express quote is available through the frontend proxy");
const quote = await deliveryQuote.json();
assert.ok(quote.totalFare > 0 && quote.pricingMode === "DemoStraightLineUsd", "The API supplies the parcel fare");
const { STORES } = await loadLib("catalog", "hours");
const active = STORES.filter((s) => s.kind === "food");
const routes = ["/", "/plus", "/plus/trips", "/plus/shopping", "/plus/wallet", "/plus/kitchen", "/plus/bulk", "/plus/scan", "/plus/claims", "/plus/analytics", "/track", "/assistant", "/food", "/favorites", "/express", "/deliveries", "/ride", "/rides", "/cart", "/orders", "/profile", "/wallet", "/driver", "/recover", "/security", "/support", "/earnings", "/messages", "/rewards", "/login", "/register", "/merchant", "/merchant/register", "/admin", "/admin/login", "/partners/00000000-0000-0000-0000-000000000000", "/credits"];

for (const route of routes) {
  const response = await fetch(new URL(route, base), { redirect: "manual" });
  assert.equal(response.status, 200, route);
  const html = await response.text();
  if (route === "/") {
    assert.ok(html.includes('href="/assistant"'), "Home links to the shopping assistant");
    assert.ok(html.includes('href="/express"'), "Home links to Express");
    assert.ok(!html.includes('href="/mart"'), "Mart is absent from home navigation");
    assert.ok(html.includes('href="/merchant"'), "Home navigation links to the merchant portal");
  }
  if (route === "/express") assert.ok(html.includes("Shop &amp; deliver") && html.includes('href="/express/send"'), "Express shop links to the separate parcel form");
  if (route === "/merchant/register") {
    for (const field of ["businessName", "ownerName", "contactPhone", "email", "address", "city", "openingHours", "description"])
      assert.ok(html.includes(`name="${field}"`), `Merchant registration includes ${field}`);
    assert.ok(!html.includes('name="category"'), "GrabFood registration does not ask for a specialty");
    for (const service of ["GrabRide", "GrabFood", "GrabExpress"])
      assert.ok(html.includes(`value="${service}"`), `Merchant registration offers ${service}`);
  }
  if (route === "/login" || route === "/register") {
    const fields = [...html.matchAll(/<input\b[^>]*\bname="([^"]+)"/g)].map((match) => match[1]);
    assert.deepEqual(fields, ["phoneNumber", "password"], `${route}: phone/password only`);
    assert.ok(html.includes('type="tel"'), `${route}: phone keypad`);
    assert.ok(html.includes('type="password"'), `${route}: password hidden initially`);
    assert.ok(html.includes('aria-controls="password"'), `${route}: password visibility control`);
  }
  console.log(`PASS ${route}`);
}

assert.equal((await fetch(new URL("/express/send", base))).status, 200, "Parcel booking is reachable");
const mart = await fetch(new URL("/mart", base), { redirect: "manual" });
assert.equal(mart.status, 307);
assert.equal(mart.headers.get("location"), "/express");

for (const route of ["/does-not-exist", "/store/does-not-exist"]) {
  const response = await fetch(new URL(route, base));
  const html = await response.text();
  // A dynamic notFound after a streamed shell keeps 200; Next injects noindex.
  assert.ok(response.status === 404 || (route.startsWith("/store/") && response.status === 200), route);
  assert.ok(html.includes('name="robots" content="noindex"'), `${route}: noindex`);
}
const legacy = await fetch(new URL("/store/daily-mart", base), { redirect: "manual" });
assert.equal(legacy.status, 307);
assert.equal(legacy.headers.get("location"), "/express");
// The sample restaurants are seeded into SQL; their old static pages open the partner storefronts.
for (const store of active) {
  const moved = await fetch(new URL(`/store/${store.id}`, base), { redirect: "manual" });
  assert.equal(moved.status, 307, `/store/${store.id}`);
  assert.match(moved.headers.get("location") ?? "", /^\/partners\/0b8f7a52-6c1d-4e5a-9a43-5c2f0d1e7a0[1-6]$/, `/store/${store.id} redirect`);
}

const photos = [...new Set(active.flatMap((s) => s.photo ? [s.photo.src] : []))];
for (const path of photos) {
  assert.equal((await fetch(new URL(path, base))).status, 200, path);
  const optimized = new URL("/_next/image", base);
  optimized.search = new URLSearchParams({ url: path, w: "640", q: "75" }).toString();
  const response = await fetch(optimized);
  assert.equal(response.status, 200, `Optimized photo: ${path}`);
  assert.ok(response.headers.get("content-type")?.startsWith("image/"));
}
console.log(`PASS ${routes.length} pages, redirects/not-found handling, ${photos.length} raw and optimized photos`);
