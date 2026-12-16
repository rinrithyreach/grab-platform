import assert from "node:assert/strict";
import test from "node:test";
import { loadLib, loadLibGroup } from "./load-lib.mjs";

const product = (id, title, price, shop = id) => ({
  id, title, price, imageUrl: "", description: "", stock: 3,
  merchant: { id: shop, businessName: "Store " + shop, isOpen: true, service: "GrabFood" },
});

test("assistant ranks real inventory, understands follow-ups, filters budgets in USD and KHR", async () => {
  const { understand, matchProducts } = await loadLib("shopping-assistant", "currency", "merchant-content");
  const catalogue = [
    product("a", "Fried rice", 4.5), product("b", "Pork rice", 5), product("c", "Chicken rice", 3),
    product("d", "Green tea", 2), product("e", "Chocolate cake", 2.5), product("f", "បាយឆា", 3),
    { ...product("g", "Rice", 1), stock: 0 },
    { ...product("h", "Rice", 1), merchant: { service: "GrabFood", isOpen: false } },
  ];
  const ids = q => matchProducts(catalogue, q).offers.map(o => o.id);
  const rice = understand("Find me rice under $5");
  assert.deepEqual(ids(rice), ["c", "a"]);
  const compare = understand("Compare prices", rice);
  assert.deepEqual(ids(compare), ["c", "a"]);
  assert.deepEqual(ids(understand("up to 12,300 KHR", compare)), ["c"]);
  assert.deepEqual(ids(understand("Something sweet", compare)), ["e"]);
  assert.deepEqual(ids(understand("Drinks under $3")), ["d"]);
  assert.deepEqual(ids(understand("ភេសជ្ជៈ ក្រោម ៣ ដុល្លារ")), ["d"]);
  assert.deepEqual(ids(understand("បាយ ក្រោម ៥ ដុល្លារ")), ["f"]);
  assert.deepEqual(ids(understand("Compare chicken rice")), ["c"]);
  assert.deepEqual(ids(understand("Compare tea and cake")), ["d", "e"]);
  const noodle = { ...product("n", "Beef Noodle Soup", 3), description: "Slow-cooked beef broth with rice noodles, herbs and tender beef slices." };
  assert.equal(matchProducts([noodle], understand("គុយទាវ")).offers[0]?.id, "n");
  assert.deepEqual(ids(understand("unlisted item")), []);
  assert.deepEqual(ids(understand("Show more", understand("rice"))), []);
});

test("a mixed cart preserves customizations, syncs, caps stores and returns to single checkout", async () => {
  const original = globalThis.window;
  const values = new Map();
  const target = new EventTarget();
  target.localStorage = { getItem: k => values.get(k) ?? null, setItem: (k,v) => values.set(k,v), removeItem: k => values.delete(k) };
  globalThis.window = target;
  try {
    const { cart, "partner-cart": basket, "local-store": local } = await loadLibGroup(
      "cart", "partner-cart", "wallet", "local-store", "pricing", "catalog", "brand", "hours");
    local.selectLocalAccount("customer");
    const add = offer => cart.addPartnerItem(offer, () => assert.fail("must keep existing stores"), 1, true);
    const meal = product("a:small+egg", "Rice", 4, "A");
    assert.equal(add(meal), "ok");
    assert.equal(add(product("b", "Tea", 1)), "ok");
    assert.equal(add(meal), "ok");
    const groups = () => basket.partnerGroups(basket.partnerCart());
    assert.equal(groups().length, 2);
    assert.deepEqual(basket.partnerOrderItem(groups()[0].lines[0]), {
      listingId: "a", choiceId: "small", addOnIds: ["egg"], quantity: 2,
    });
    assert.equal(basket.partnerTotals(basket.partnerCart()).subtotal, 9);
    assert.equal(local.getAccountCache().data["grab-partner-cart-v1"].lines[1].merchantId, "b");
    assert.equal(add(product("c", "Coffee", 2)), "ok");
    assert.equal(add(product("d", "Cake", 2)), "ok");
    assert.equal(add(product("e", "Juice", 3)), "limit");
    const previous = basket.partnerCart();
    for (const id of ["b", "c", "d"]) basket.setPartnerQty(id, 0);
    basket.clearSubmittedPartnerCart(previous);
    assert.equal(groups().length, 1);
    assert.equal(basket.partnerCart().merchantName, "Store A");
    assert.equal(basket.partnerCart().lines[0].merchantId, undefined);
  } finally { globalThis.window = original; }
});
