import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { pathToFileURL } from "node:url";
import { createRequire } from "node:module";
import { act, createElement } from "react";
import { JSDOM } from "jsdom";
import ts from "typescript";

const require = createRequire(import.meta.url);
const source = (code) => "data:text/javascript;base64," + Buffer.from(code).toString("base64");
const modulePath = (name) => pathToFileURL(require.resolve(name)).href;
const react = modulePath("react");
const imports = {
  react,
  "react/jsx-runtime": modulePath("react/jsx-runtime"),
  "next/link": source(
    'import {createElement} from "' + react + '"; export default props=>createElement("a",props)',
  ),
  "next/navigation": source("export const usePathname=()=>globalThis.__plus.path"),
  "@/lib/auth": source("export const useAuth=()=>globalThis.__plus"),
  "@/lib/cart": source("export const addPartnerItem=()=>{},useShop=()=>({cart:{lines:[]}})"),
  "@/lib/partner-cart": source("export const usePartnerCart=()=>({lines:[]})"),
  "@/lib/api": source("export class ApiError extends Error {}"),
  qrcode: source("export default {toDataURL:async()=> 'data:image/png;base64,AAAA'}"),
  jsqr: modulePath("jsqr"),
};
async function compile(path) {
  let code = ts.transpileModule(await readFile(new URL("../" + path, import.meta.url), "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext, jsx: ts.JsxEmit.ReactJSX },
  }).outputText;
  for (const [name, url] of Object.entries(imports))
    code = code.replaceAll(JSON.stringify(name), JSON.stringify(url));
  return source(code);
}
for (const lib of ["shopping-plans", "parcel-csv", "places"])
  imports["@/lib/" + lib] = await compile("lib/" + lib + ".ts");
imports["@/components/Plus"] = await compile("components/Plus.tsx");
const Layout = (await import(await compile("app/plus/layout.tsx"))).default;

test("service screens render by role, and a changed trip requires a new estimate", async (t) => {
  const dom = new JSDOM('<div id="app"></div>', { url: "http://localhost/plus" });
  const prior = {
    document: globalThis.document,
    window: globalThis.window,
    IS_REACT_ACT_ENVIRONMENT: globalThis.IS_REACT_ACT_ENVIRONMENT,
  };
  Object.assign(globalThis, { window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true });
  const data = {
    trips: [],
    claims: [],
    benefits: { demo: true, balance: 10, gifts: [] },
    insights: {
      buyers: 2,
      repeat: 1,
      prior: 4,
      retained: 2,
      views: 8,
      carts: 4,
      converted: 1,
      abandoned: 3,
      date: "2026-12-17",
      forecast: [],
    },
    kitchen: {
      kitchenLimit: 0,
      revenue: 0,
      commission: 0,
      cost: 0,
      other: 0,
      profit: 0,
      expenses: [],
      ingredients: [],
      supplies: [],
      recipes: [],
      branches: [],
      listings: [],
    },
  };
  const calls = [];
  const api = {
    read: async (path) => data[path.slice(5)],
    post: async (path, body) => {
      calls.push({ path, body });
      if (path === "plus/estimate") return { fare: 4, km: 2, minutes: 6, road: false, percent: 100 };
      return { matched: false };
    },
  };
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("app"));
  t.after(async () => {
    await act(async () => root.unmount());
    Object.assign(globalThis, prior);
    delete globalThis.__plus;
    dom.window.close();
  });
  async function open(slug, role) {
    globalThis.__plus = { api, ready: true, path: "/plus/" + slug, user: { id: "demo-" + role, role } };
    const Page = (await import(await compile("app/plus/" + slug + "/page.tsx"))).default;
    await act(async () => root.render(createElement(Layout, {}, createElement(Page))));
  }
  for (const [slug, role, title] of [
    ["kitchen", "Customer", "requires a different account"],
    ["kitchen", "Merchant", "Kitchen capacity"],
    ["scan", "Merchant", "Record a handoff"],
    ["analytics", "Admin", "25%"],
    ["claims", "Admin", "No damage claims"],
    ["wallet", "Customer", "Gift inbox"],
    ["shopping", "Customer", "Compare delivered baskets"],
    ["bulk", "Customer", "Preview fares"],
    ["trips", "Customer", "Check fare"],
  ]) {
    await open(slug, role);
    assert.ok(document.body.textContent.includes(title), slug + " " + role + " should show " + title);
  }
  const click = async (label) =>
    act(async () => [...document.querySelectorAll("button")].find((b) => b.textContent.includes(label)).click());
  await click("Check fare");
  assert.match(document.body.textContent, /Confirm booking/);
  await click("Add stop");
  assert.doesNotMatch(document.body.textContent, /Confirm booking/);
  await click("Check fare");
  await click("Confirm booking");
  assert.equal(calls.at(-1).body.stops.length, 3);
  assert.equal(calls.at(-1).body.confirm, 4);
  assert.equal(calls.at(-1).path, "plus/trips");
  assert.match(document.body.textContent, /Booked/);
});
