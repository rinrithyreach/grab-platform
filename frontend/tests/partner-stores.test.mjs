import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import ts from "typescript";
import { loadLib } from "./load-lib.mjs";

// The sample restaurants are seeded into SQL by backend/Services/SampleCatalog.cs. The Food page lists them
// from the API, and the old static /store/<slug> links redirect to their partner pages.
const seeder = await readFile(new URL("../../backend/Services/SampleCatalog.cs", import.meta.url), "utf8");
const seededStores = [...seeder.matchAll(/new\(Guid\.Parse\("([0-9a-f-]+)"\), "([\w-]+)", "[^"]+", "([^"]+)"/g)]
  .map(([, id, slug, category]) => ({ id, slug, category }));
const seededItems = [...seeder.matchAll(/^\s+new\("[\w-]+", "([^"]+)", "([^"]+)", [\d.]+m/gm)].map(([, title, description]) => ({ title, description }));
const english = (en) => en;
const khmer = (_en, km) => km;
const money = (n) => `$${n.toFixed(2)}`;

test("every static food store redirects to the partner page of the restaurant seeded with the same slug", async () => {
  const config = await readFile(new URL("../next.config.ts", import.meta.url), "utf8");
  const map = Object.fromEntries([...config.match(/const SAMPLE_RESTAURANTS[^{]*\{([^}]*)\}/)[1].matchAll(/"([\w-]+)": "([0-9a-f-]+)"/g)].map(([, slug, id]) => [slug, id]));
  assert.equal(seededStores.length, 6);
  assert.deepEqual(map, Object.fromEntries(seededStores.map((s) => [s.slug, s.id])));
  const { STORES } = await loadLib("catalog", "hours");
  assert.deepEqual(STORES.filter((s) => s.kind === "food").map((s) => s.id).sort(), Object.keys(map).sort());
  assert.match(config, /source: `\/store\/\$\{slug\}`, destination: `\/partners\/\$\{id\}`/);
});

test("seeded dishes and categories keep their Khmer names, and edited copy is never replaced", async () => {
  const content = await loadLib("merchant-content");
  assert.equal(seededItems.length, 21);
  for (const item of seededItems) {
    const km = content.merchantProductText(item.title, item.description, "GrabFood", "km");
    assert.notEqual(km.title, item.title, `${item.title} has a Khmer name`);
    assert.match(km.title + km.description, /[\u1780-\u17FF]/u);
    assert.deepEqual(content.merchantProductText(item.title, item.description, "GrabFood", "en"), item);
  }
  assert.deepEqual(content.merchantProductText("Beef Noodle Soup", "Our own recipe", "GrabFood", "km"), { title: "Beef Noodle Soup", description: "Our own recipe" });
  assert.equal(content.merchantProductTitle("Margherita", "km", "GrabFood"), "ភីហ្សាម៉ាហ្គារីតា");
  assert.ok(content.translatedSearch("ភីហ្សា").includes("Margherita"));
  for (const { category } of seededStores) assert.match(content.merchantCategory(category, "km"), /[\u1780-\u17FF]/u);
  assert.equal(content.merchantCategory("Seafood", "km"), "Seafood");
  assert.equal(content.merchantCategory("Pizza", "en"), "Pizza");
});

test("store deals read naturally in both languages", async () => {
  const { storePromotionLabel, matchCategory } = await loadLib("store-promotions");
  const deal = (kind, more = {}) => ({ kind, value: 0, buyQuantity: 0, freeQuantity: 0, firstOrderOnly: false, minSubtotal: 0, ...more });
  assert.equal(storePromotionLabel(deal("percent", { value: 20, firstOrderOnly: true }), english, money), "20% off your first order");
  assert.equal(storePromotionLabel(deal("percent", { value: 20, firstOrderOnly: true }), khmer, money), "បញ្ចុះ 20% លើការបញ្ជាទិញដំបូង");
  assert.equal(storePromotionLabel(deal("freeDelivery"), english, money), "Free delivery");
  assert.equal(storePromotionLabel(deal("buyGetFree", { buyQuantity: 2, freeQuantity: 1 }), english, money), "Buy 2, get 1 free");
  assert.equal(storePromotionLabel(deal("buyGetFree", { buyQuantity: 2, freeQuantity: 1 }), khmer, money), "ទិញ 2 ថែម 1");
  assert.equal(storePromotionLabel(deal("amount", { value: 2, minSubtotal: 10 }), english, money), "$2.00 off · over $10.00");
  assert.equal(matchCategory(["Pizza", "Noodles"], "pizza"), "Pizza");
  assert.equal(matchCategory(["Pizza"], "Sushi"), "All");
  assert.equal(matchCategory(["Pizza"], undefined), "All");
});

test("the client reads public store cards and resolves their cover photos", async (t) => {
  const source = await readFile(new URL("../lib/api.ts", import.meta.url), "utf8");
  const { outputText } = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
  const { createApiClient } = await import(`data:text/javascript;base64,${Buffer.from(outputText).toString("base64")}`);
  const calls = [];
  t.mock.method(globalThis, "fetch", async (url, options) => {
    calls.push({ url, headers: new Headers(options.headers) });
    return Response.json([{ merchant: { id: "m1" }, coverUrl: "/api/merchant-images/i1", listings: 1, fromPrice: 1, rating: null, reviews: 0, promotions: [] }]);
  });
  const api = createApiClient("https://api.example");
  const [store] = await api.stores("GrabFood");
  assert.equal(calls[0].url, "https://api.example/api/merchants/stores?service=GrabFood");
  assert.equal(store.coverUrl, "https://api.example/api/merchant-images/i1");
});

test("the Food page lists database restaurants, open ones first, with deals, ratings and filters", async (t) => {
  const { JSDOM } = await import("jsdom");
  const { createRequire } = await import("node:module");
  const { pathToFileURL } = await import("node:url");
  const { act, createElement: h } = await import("react");
  const require = createRequire(import.meta.url);
  const data = (code) => `data:text/javascript;base64,${Buffer.from(code).toString("base64")}`;
  const react = pathToFileURL(require.resolve("react")).href;
  const jsx = pathToFileURL(require.resolve("react/jsx-runtime")).href;
  async function compile(path, imports = {}) {
    let { outputText } = ts.transpileModule(await readFile(new URL(path, import.meta.url), "utf8"),
      { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext, jsx: ts.JsxEmit.ReactJSX } });
    for (const [name, url] of Object.entries({ react, "react/jsx-runtime": jsx, ...imports })) outputText = outputText.replaceAll(`from "${name}"`, `from "${url}"`);
    return data(outputText);
  }
  const dom = new JSDOM('<div id="root"></div>', { url: "http://localhost:3000/food" });
  const previous = { window: globalThis.window, document: globalThis.document, IS_REACT_ACT_ENVIRONMENT: globalThis.IS_REACT_ACT_ENVIRONMENT };
  Object.assign(globalThis, { window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true });
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(dom.window.document.getElementById("root"));
  t.after(async () => { try { await act(async () => root.unmount()); } finally { dom.window.close(); Object.assign(globalThis, previous); delete globalThis.testAuth; } });

  const merchant = (id, businessName, category, isOpen = true) => ({ id, businessName, category, isOpen, service: "GrabFood", description: "", city: "Phnom Penh" });
  const promo = { kind: "percent", value: 20, buyQuantity: 0, freeQuantity: 0, firstOrderOnly: true, minSubtotal: 0 };
  const rows = [
    { merchant: merchant("closed", "Late Night Pho", "Noodles", false), coverUrl: "/c.jpg", listings: 2, fromPrice: 2, rating: 4.9, reviews: 9, promotions: [] },
    { merchant: merchant("noodle", "Golden Noodle House", "Noodles"), coverUrl: "/n.jpg", listings: 4, fromPrice: 1, rating: null, reviews: 0, promotions: [promo] },
    { merchant: merchant("pizza", "Pizza Lab", "Pizza"), coverUrl: "/p.jpg", listings: 3, fromPrice: 2, rating: 4.25, reviews: 4, promotions: [] },
  ];
  let fail = true;
  const api = { stores: async (service) => { assert.equal(service, "GrabFood"); if (fail) { fail = false; throw new Error("offline"); } return rows; } };
  globalThis.testAuth = { api };
  const imports = {
    "next/link": data(`import { createElement } from "${react}"; export default ({ href, ...props }) => createElement("a", { href, ...props });`),
    "@/lib/auth": data("export const useAuth = () => globalThis.testAuth;"),
    "@/lib/brand": data("export const money = n => '$' + n.toFixed(2);"),
    "@/lib/i18n": data("export const useT = () => ({ t: key => key, pick: en => en, lang: 'en' });"),
    "@/lib/merchant-content": await compile("../lib/merchant-content.ts"),
    "@/lib/search": await compile("../lib/search.ts"),
    "@/lib/store-promotions": await compile("../lib/store-promotions.ts"),
    "./Select": data(`import { createElement } from "${react}"; export default ({ value, onChange, options, label }) => createElement("select", { "aria-label": label, value, onChange: e => onChange(e.target.value) }, options.map(o => createElement("option", { key: o.value, value: o.value }, o.label)));`),
    "./Skeleton": data(`import { createElement } from "${react}"; export const OfferGridSkeleton = () => createElement("p", null, "loading");`),
  };
  const Browser = (await import(await compile("../components/PartnerStoreBrowser.tsx", imports))).default;
  const doc = dom.window.document;
  const names = () => [...doc.querySelectorAll("h3")].map((n) => n.textContent);
  const flush = () => act(async () => { await new Promise((r) => setTimeout(r, 0)); });

  await act(async () => root.render(h(Browser, { initialCategory: "noodles" })));
  await flush();
  assert.match(doc.querySelector("[role=alert]").textContent, /could not be loaded/);
  await act(async () => { [...doc.querySelectorAll("button")].find((b) => b.textContent === "Try again").click(); });
  await flush();
  // ?category=noodles pre-selects the Noodles chip, and the closed store sorts after the open one.
  assert.deepEqual(names(), ["Golden Noodle House", "Late Night Pho"]);
  const cards = [...doc.querySelectorAll("a")];
  assert.equal(cards[0].getAttribute("href"), "/partners/noodle");
  assert.match(cards[0].textContent, /20% off your first order/);
  assert.match(cards[0].textContent, /New/);
  assert.match(cards[0].textContent, /From \$1\.00/);
  assert.match(cards[1].textContent, /Closed now/);
  assert.match(cards[1].textContent, /★ 4\.9 \(9\)/);

  const chip = (label) => [...doc.querySelectorAll("button[aria-pressed]")].find((b) => b.textContent === label);
  assert.equal(chip("Noodles").getAttribute("aria-pressed"), "true");
  await act(async () => { chip("browse.all").click(); });
  assert.deepEqual(names(), ["Golden Noodle House", "Pizza Lab", "Late Night Pho"]);

  const select = doc.querySelector("select");
  await act(async () => { select.value = "rating"; select.dispatchEvent(new dom.window.Event("change", { bubbles: true })); });
  assert.deepEqual(names(), ["Pizza Lab", "Golden Noodle House", "Late Night Pho"], "Rated stores first; closed stores stay last");

  const search = doc.querySelector("input[type=search]");
  const setter = Object.getOwnPropertyDescriptor(dom.window.HTMLInputElement.prototype, "value").set;
  await act(async () => { setter.call(search, "pizzas"); search.dispatchEvent(new dom.window.Event("input", { bubbles: true })); });
  assert.deepEqual(names(), ["Pizza Lab"]);
  await act(async () => { setter.call(search, "sushi"); search.dispatchEvent(new dom.window.Event("input", { bubbles: true })); });
  assert.match(doc.body.textContent, /browse\.noMatches/);
});
