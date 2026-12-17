import test from "node:test";
import assert from "node:assert/strict";
import { loadLib } from "./load-lib.mjs";
const { parseParcels, sampleCSV } = await loadLib("parcel-csv");
const { week, baskets, alternatives } = await loadLib("shopping-plans");

const item = (id, title, price, stock = 10, store = "a") => ({
  id,
  title,
  price,
  stock,
  description: "",
  merchant: { id: store, service: "GrabFood", isOpen: true },
});
const options = [
  item("1", "Chicken rice", 3, 4),
  item("2", "Vegan rice", 2, 7, "b"),
  item("3", "Green tea", 1),
  item("4", "Vegan noodles", 1, 0),
];
test("weekly plan respects exclusions, stock, budget and previous dishes", () => {
  const plan = week(options, ["1"], 18, "rice", "");
  assert.equal(plan.length, 7);
  assert.equal(plan[0].id, "1");
  assert.ok(plan.filter((x) => x.id === "1").length <= 4);
  assert.ok(plan.reduce((n, x) => n + x.price, 0) <= 18);
  assert.equal(week(options, [], 13, "vegan", "").length, 0);
  assert.ok(week(options, [], 20, "rice", "chicken").every((x) => x.id === "2"));
});
test("basket candidates include each first store and omit unavailable substitutes", () => {
  const plans = baskets("rice, tea", options);
  assert.equal(plans.length, 3);
  assert.deepEqual(new Set(plans.map((p) => p[0].merchant.id)), new Set(["a", "b"]));
  assert.equal(alternatives("rice", 3, options, "1")[0].id, "2");
  assert.equal(baskets("rice, rice", [item("1", "rice", 1, 1)]).length, 0);
});
test("parcel CSV preserves quoted commas and phone zeros, validates before booking", () => {
  const [parcel] = parseParcels(sampleCSV, { pickupAddress: "Central Market" });
  assert.equal(parcel.stops[0].recipientPhone, "012345678");
  assert.equal(parcel.stops[0].address, "House 9, Street 21");
  assert.equal(parcel.requireDeliveryPin, true);
  assert.throws(() => parseParcels(sampleCSV.replace("1.2,Books", "NaN,Books"), {}));
  assert.throws(() => parseParcels("no header", {}));
});
