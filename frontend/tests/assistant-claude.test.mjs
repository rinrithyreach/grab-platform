import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import ts from "typescript";

// The assistant asks Claude on the server first. When the server reports it unavailable (503), it answers
// with the on-device model instead and stops asking Claude; a busy server (429) only skips one message.
test("the assistant sends the visible conversation to Claude and falls back to the on-device model", async (t) => {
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
  const dom = new JSDOM('<div id="root"></div>', { url: "http://localhost:3000/assistant" });
  const previous = { window: globalThis.window, document: globalThis.document, IS_REACT_ACT_ENVIRONMENT: globalThis.IS_REACT_ACT_ENVIRONMENT };
  Object.assign(globalThis, { window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true });
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(dom.window.document.getElementById("root"));
  t.after(async () => { try { await act(async () => root.unmount()); } finally { dom.window.close(); Object.assign(globalThis, previous); delete globalThis.testAuth; } });

  const apiModule = data("export class ApiError extends Error { constructor(status) { super('Request failed (' + status + ')'); this.status = status; } }");
  const { ApiError } = await import(apiModule);
  const offer = (id, title) => ({ id, title, price: 2, merchant: { id: "m", businessName: "Store" } });
  const chats = [];
  let reply = () => ({ message: "Beef Noodle Soup is $3.50 at Golden Noodle House.", products: [offer("soup", "Beef Noodle Soup")], refused: false });
  let localPages = 0;
  const api = {
    assistantStatus: async () => ({ available: true, model: "claude-opus-5-5" }),
    assistantChat: async (body) => { chats.push(structuredClone(body)); return reply(); },
    merchantOffers: async () => { localPages++; return [offer("tea", "Iced Lemon Tea")]; },
  };
  globalThis.testAuth = { api, user: null };
  const stub = (code) => data(`import { createElement as h } from "${react}"; ${code}`);
  const imports = {
    "next/link": stub("export default ({ href, ...props }) => h('a', { href, ...props });"),
    "@/lib/auth": data("export const useAuth = () => globalThis.testAuth; export const errorMessage = e => e.message;"),
    "@/lib/i18n": data("export const useT = () => ({ t: key => key, pick: en => en, lang: 'en' });"),
    "@/lib/brand": data("export const money = n => '$' + n.toFixed(2);"),
    "@/lib/shopping-assistant": data("export const understand = () => ({}); export const matchProducts = (catalogue) => ({ total: catalogue.length, offers: catalogue, hasMore: false });"),
    "@/lib/partner-cart": data("export const usePartnerCart = () => []; export const partnerTotals = () => ({ count: 0, subtotal: 0 });"),
    "@/lib/api": apiModule,
    "@/components/PartnerCartControls": stub("export const PartnerAddButton = () => h('button', null, 'Add');"),
    "@/components/MerchantOfferCard": stub("export default ({ offer, children }) => h('article', null, h('h3', null, offer.title), children);"),
    "@/components/BackButton": stub("export default () => null;"),
    "@/components/Icon": stub("export default () => null;"),
  };
  const Page = (await import(await compile("../app/assistant/page.tsx", imports))).default;
  const doc = dom.window.document;
  const flush = () => act(async () => { await new Promise((r) => setTimeout(r, 0)); });
  const input = () => doc.querySelector("input");
  const setter = Object.getOwnPropertyDescriptor(dom.window.HTMLInputElement.prototype, "value").set;
  async function ask(text) {
    await act(async () => { setter.call(input(), text); input().dispatchEvent(new dom.window.Event("input", { bubbles: true })); });
    await act(async () => { doc.querySelector("form").dispatchEvent(new dom.window.Event("submit", { bubbles: true, cancelable: true })); });
    await flush();
  }
  const products = () => [...doc.querySelectorAll("h3")].map((n) => n.textContent);

  await act(async () => root.render(h(Page)));
  await flush();
  assert.match(doc.body.textContent, /Claude AI/);
  assert.match(doc.body.textContent, /sent to Claude, an AI by Anthropic/);

  await ask("noodle soup");
  assert.deepEqual(chats[0], { messages: [{ role: "user", text: "noodle soup" }], lang: "en" });
  assert.match(doc.body.textContent, /Beef Noodle Soup is \$3\.50/);
  assert.match(doc.body.textContent, /Answered by Claude/);
  assert.deepEqual(products(), ["Beef Noodle Soup"]);
  assert.equal(localPages, 0);

  // Busy: this message is answered on the device, the next goes to Claude again with the whole conversation.
  reply = () => { throw new ApiError(429); };
  await ask("and a drink");
  assert.equal(localPages, 1);
  assert.match(doc.body.textContent, /Answered on this device/);
  assert.deepEqual(products(), ["Iced Lemon Tea"]);
  reply = () => ({ message: "Try the iced tea.", products: [], refused: false });
  await ask("cheaper?");
  assert.deepEqual(chats.at(-1).messages.map((m) => m.role), ["user", "assistant", "user", "assistant", "user"]);
  assert.equal(chats.at(-1).messages[1].text, "Beef Noodle Soup is $3.50 at Golden Noodle House.");

  // Unavailable: answered on the device, and Claude is not asked again in this visit.
  reply = () => { throw new ApiError(503); };
  const asked = chats.length;
  await ask("rice");
  await ask("dessert");
  assert.equal(chats.length, asked + 1);
  assert.equal(localPages, 3);
  assert.match(doc.body.textContent, /On-device AI/);
  assert.match(doc.body.textContent, /Your messages stay in this tab/);
});
