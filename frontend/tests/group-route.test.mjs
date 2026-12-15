import assert from "node:assert/strict";
import test from "node:test";
import { loadLib } from "./load-lib.mjs";

test("only a group landing page, group invite or restaurant ID can be used for the customer return path", async () => {
  const { authDestination } = await loadLib("auth-destination");
  const id = "c45e98a7-85f5-4d97-9035-41b11dc5c700";
  const next = path => "?next=" + encodeURIComponent(path);
  for (const url of ["/groups", "/groups?id=" + id, "/groups?store=" + id]) {
    assert.equal(authDestination("Customer", next(url)), url);
    assert.equal(authDestination("Driver", next(url)), "/driver");
  }
  for (const url of ["//groups", "/groups?id=external", "/groups?store=" + id + "&to=elsewhere", "/groups?id=" + id + "#x"])
    assert.equal(authDestination("Customer", next(url)), "/");
});

test("Express retains the pickup and finds the shortest open route even when the nearest stop first is worse", async () => {
  const { optimalStops } = await loadLib("places");
  const point = lng => ({ lat: 0, lng });
  const points = [0, 1, 2, 7, -2, 3].map(point);
  const route = optimalStops(points);
  assert.deepEqual(route.order, [0, 4, 1, 2, 5, 3]);
  assert.ok(route.before > route.best);
  const sorted = route.order.map(i => points[i]);
  assert.equal(optimalStops(sorted).changed, false);
  assert.deepEqual(points.map(p => p.lng), [0, 1, 2, 7, -2, 3]);
  assert.throws(() => optimalStops([...points, point(4)]), RangeError);
});

test("Express respects repeated locations without proposing a leg of zero length", async () => {
  const { PLACES, optimalStops } = await loadLib("places");
  assert.deepEqual(optimalStops([PLACES[0], PLACES[0], PLACES[1]]).order, [0, 2, 1]);
  assert.equal(optimalStops([PLACES[0], PLACES[0], PLACES[0]]).best, Infinity);
  assert.equal(optimalStops([PLACES[0], PLACES[1]]).changed, false);
});
