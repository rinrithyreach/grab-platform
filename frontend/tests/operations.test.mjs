import assert from "node:assert/strict";
import test from "node:test";
import { loadLib } from "./load-lib.mjs";

test("driver sign-in always opens assigned jobs, including when returning from checkout", async () => {
  const { authDestination } = await loadLib("auth-destination");
  assert.equal(authDestination("Driver", "?next=/cart"), "/driver");
  assert.equal(authDestination("Customer", "?next=/driver"), "/");
});

test("Khmer search includes translated food names and preserves the original search as one parameter", async t => {
  const { translatedSearch } = await loadLib("merchant-content");
  assert.ok(translatedSearch("បាយឆា").includes("Chicken Fried Rice"));
  assert.deepEqual(translatedSearch("nonexistent"), []);
  const { createApiClient } = await loadLib("api");
  const api = createApiClient("http://localhost:5000");
  const query = "បាយឆា & tea?#1";
  t.mock.method(globalThis, "fetch", async url => {
    assert.deepEqual([...new URL(url).searchParams], [["search", query]]);
    return Response.json([]);
  });
  assert.deepEqual(await api.searchOffers(query), []);
});

test("sample top-ups and SQL wallet credits stay separate", async () => {
  const { getPaymentProvider } = await loadLib("payments", "local-store", "currency");
  const backend = { createTopUp: async (amount, currency) => ({ id: "sql", amount, currency }) };
  const merchant = getPaymentProvider(backend, true);
  assert.equal(merchant.kind, "api");
  assert.equal(merchant.simulatePaid, undefined);
  assert.deepEqual(await merchant.create(10, "KHR"), { id: "sql", amount: 10, currency: "KHR" });
  assert.equal(getPaymentProvider(backend).kind, "demo");
});

test("admin queue pagination, refund decisions and stopping food tracking use the correct API methods", async t => {
  const { createApiClient } = await loadLib("api");
  const api = createApiClient("http://localhost:5000");
  const calls = [];
  t.mock.method(globalThis, "fetch", async (url, options) => {
    const { pathname, search } = new URL(url);
    calls.push([options.method, pathname + search, options.body && JSON.parse(options.body)]);
    return Response.json([]);
  });
  await api.queue("refunds", undefined, 2);
  await api.decide("refunds", "id", "Approved", "Delivery problem");
  await api.updateFoodLocation("order", null);
  assert.deepEqual(calls, [
    ["GET", "/api/admin/operations/refunds?page=2", undefined],
    ["POST", "/api/admin/operations/refunds/id", { action: "Approved", reason: "Delivery problem" }],
    ["DELETE", "/api/driver-jobs/order/location", undefined],
  ]);
});
