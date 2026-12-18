import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import ts from "typescript";
import { loadLib } from "./load-lib.mjs";

// Cancellation fees, no-shows and SOS: the display rules mirror the backend, and the client sends
// exactly the fee the passenger confirmed.
const safety = await loadLib("ride-safety");
const english = (en) => en;
const khmer = (_en, km) => km;
const money = (n) => `$${n.toFixed(2)}`;
const time = () => "10:30";
const minutes = (n) => n * 60_000;

test("a no-show can be reported five minutes after arrival, or after a later scheduled pickup", () => {
  const arrived = "2026-12-17T10:00:00Z";
  assert.equal(safety.noShowFrom({ status: "Accepted", arrivedAt: null, scheduledFor: null }), null);
  assert.equal(safety.noShowFrom({ status: "InProgress", arrivedAt: arrived, scheduledFor: null }), null);
  assert.equal(safety.noShowFrom({ status: "Accepted", arrivedAt: arrived, scheduledFor: null }), Date.parse(arrived) + minutes(5));
  assert.equal(safety.noShowFrom({ status: "Accepted", arrivedAt: arrived, scheduledFor: "2026-12-17T10:20:00Z" }), Date.parse("2026-12-17T10:25:00Z"));
  assert.equal(safety.countdown(minutes(4) + 5_000), "4:05");
  assert.equal(safety.countdown(-1), "0:00");
});

test("SOS stays available during a ride and for 30 minutes after it ends", () => {
  const now = Date.parse("2026-12-17T12:00:00Z");
  for (const status of ["Pending", "Accepted", "InProgress"]) assert.ok(safety.sosAvailable({ status, completedAt: null, cancelledAt: null }, now));
  assert.ok(safety.sosAvailable({ status: "Completed", completedAt: new Date(now - minutes(10)).toISOString(), cancelledAt: null }, now));
  assert.ok(safety.sosAvailable({ status: "Cancelled", completedAt: null, cancelledAt: new Date(now - minutes(29)).toISOString() }, now));
  assert.ok(!safety.sosAvailable({ status: "Cancelled", completedAt: null, cancelledAt: new Date(now - minutes(31)).toISOString() }, now));
  assert.ok(!safety.sosAvailable({ status: "Cancelled", completedAt: null, cancelledAt: null }, now));
  // Before the clock has a real time (server render), an ended ride shows no button.
  assert.ok(!safety.sosAvailable({ status: "Completed", completedAt: new Date(now).toISOString(), cancelledAt: null }, 0));
  assert.deepEqual(safety.EMERGENCY_NUMBERS.map((n) => n.number), ["117", "119", "118"]);
});

test("the fee depends on the vehicle, never exceeds the fare and is never charged to a guest", () => {
  assert.equal(safety.cancellationFee({ vehicleType: "Motorcycle", fare: 3, customerId: "c" }), 0.5);
  assert.equal(safety.cancellationFee({ vehicleType: "Rickshaw", fare: 3, customerId: "c" }), 0.75);
  assert.equal(safety.cancellationFee({ vehicleType: "Classic", fare: 1.2, customerId: "c" }), 1.2);
  assert.equal(safety.cancellationFee({ vehicleType: "Classic", fare: 9, customerId: null }), 0);
});

test("quotes are explained by their stable code in both languages", () => {
  const quote = (code, fee = 0, freeUntil = null) => ({ code, fee, freeUntil, message: "server text", arriveBy: null, noShowFrom: null, noShowFee: 0 });
  assert.equal(safety.quoteMessage(quote("grace", 0, "2026-12-17T10:30:00Z"), false, english, time, money), "Cancelling is free until 10:30.");
  assert.match(safety.quoteMessage(quote("fee", 0.5), true, english, time, money), /waiting at the pickup point\. Cancelling now costs \$0\.50, paid to the driver\. It is taken from your wallet/);
  assert.match(safety.quoteMessage(quote("fee", 0.5), false, english, time, money), /on the way/);
  assert.match(safety.quoteMessage(quote("late"), false, khmer, time, money), /យឺត/);
  assert.equal(safety.quoteMessage(quote("partner"), false, english, time, money), "server text");
});

test("ride history explains who cancelled and where the fee went", () => {
  const base = { cancellationFee: null, feeStatus: null, carriedFee: null, cancelReason: null, cancelledBy: null };
  assert.deepEqual(safety.feeLines(base, english, money), []);
  assert.deepEqual(safety.feeLines({ ...base, cancelledBy: "Customer", cancellationFee: 0.5, feeStatus: "Charged" }, english, money),
    ["Cancellation fee $0.50 · paid from your wallet"]);
  assert.deepEqual(safety.feeLines({ ...base, cancelledBy: "Driver", cancelReason: "no-show", cancellationFee: 1.5, feeStatus: "Due" }, english, money),
    ["Driver reported that you did not come to the pickup point.", "Cancellation fee $1.50 · added to your next ride"]);
  assert.deepEqual(safety.feeLines({ ...base, cancelledBy: "Merchant", cancelReason: "Vehicle problem" }, english, money), ["Cancelled by the driver."]);
  assert.deepEqual(safety.feeLines({ ...base, cancellationFee: 0.5, feeStatus: "Carried" }, english, money), ["Cancellation fee $0.50 · added to a later fare"]);
  assert.deepEqual(safety.feeLines({ ...base, carriedFee: 0.75 }, english, money), ["Includes $0.75 from an earlier cancellation"]);
});

test("the emergency text links the live trip and the sms link is safe to open", () => {
  const body = safety.tripMessage("https://grab.example/track#key", english);
  assert.match(body, /https:\/\/grab\.example\/track#key$/);
  assert.equal(safety.smsLink("+855 12 345-678", "a&b c"), "sms:+85512345678?body=a%26b%20c");
});

test("the client confirms the quoted fee and reaches the safety endpoints", async (t) => {
  const source = await readFile(new URL("../lib/api.ts", import.meta.url), "utf8");
  const { outputText } = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
  const { createApiClient } = await import(`data:text/javascript;base64,${Buffer.from(outputText).toString("base64")}`);
  const calls = [];
  t.mock.method(globalThis, "fetch", async (url, options) => { calls.push({ url, method: options.method, body: options.body && JSON.parse(options.body) }); return Response.json({}); });
  const api = createApiClient("/backend");
  await api.updateRideStatus("r 1", "Cancelled", undefined, { reason: "Plans changed", acceptFee: 0.5 });
  await api.updateRideStatus("r1", "InProgress", "123456");
  await api.raiseSos("r1", { latitude: 11.5, longitude: 104.9, accuracy: 8 });
  await api.rideAtPickup("r1");
  await api.adminSafety(true);
  await api.handleSafetyAlert("a1", "resolve", "Called the rider");
  assert.deepEqual(calls.map((c) => `${c.method} ${c.url}`), [
    "PATCH /backend/api/rides/r%201/status", "PATCH /backend/api/rides/r1/status", "POST /backend/api/rides/r1/sos",
    "POST /backend/api/rides/r1/at-pickup", "GET /backend/api/admin/safety?all=true", "POST /backend/api/admin/safety/a1"]);
  assert.deepEqual(calls[0].body, { status: "Cancelled", reason: "Plans changed", acceptFee: 0.5 });
  assert.deepEqual(calls[1].body, { status: "InProgress", pin: "123456" });
  assert.deepEqual(calls[5].body, { action: "resolve", note: "Called the rider" });
});

test("the cancel dialog confirms the quoted fee and the driver controls wait before a no-show", async (t) => {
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
  const dom = new JSDOM('<div id="root"></div>', { url: "http://localhost:3000/driver" });
  const previous = { window: globalThis.window, document: globalThis.document, IS_REACT_ACT_ENVIRONMENT: globalThis.IS_REACT_ACT_ENVIRONMENT };
  Object.assign(globalThis, { window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true });
  dom.window.HTMLDialogElement.prototype.showModal = function () { this.open = true; };
  dom.window.HTMLDialogElement.prototype.close = function () { this.open = false; };
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(dom.window.document.getElementById("root"));
  t.after(async () => { try { await act(async () => root.unmount()); } finally { dom.window.close(); Object.assign(globalThis, previous); } });

  let now = Date.parse("2026-12-17T10:00:00Z");
  const calls = [];
  const api = {
    rideCancellation: async () => ({ fee: 0.5, code: "fee", message: "", freeUntil: null, arriveBy: null, noShowFrom: null, noShowFee: 0.5 }),
    updateRideStatus: async (...args) => { calls.push(["status", ...args]); return { status: "Cancelled" }; },
    rideAtPickup: async (id) => { calls.push(["arrive", id]); },
  };
  const imports = {
    "@/lib/api": data("export class ApiError extends Error {}"),
    "@/lib/auth": data("export const useAuth = () => globalThis.testAuth; export const errorMessage = err => err.message;"),
    "@/lib/brand": data("export const money = n => '$' + n.toFixed(2);"),
    "@/lib/clock": data("export const useNow = () => globalThis.testNow();"),
    "@/lib/i18n": data("export const useT = () => ({ t: key => key, pick: en => en, dateLocale: 'en-US' });"),
    "@/lib/toast": data("export const toast = () => {};"),
  };
  imports["@/lib/ride-safety"] = await compile("../lib/ride-safety.ts");
  globalThis.testAuth = { api };
  globalThis.testNow = () => now;
  t.after(() => { delete globalThis.testAuth; delete globalThis.testNow; });
  const Cancel = (await import(await compile("../components/RideCancelButton.tsx", imports))).default;
  const Pickup = (await import(await compile("../components/RidePickupControls.tsx", imports))).default;
  const ride = { id: "r1", status: "Accepted", customerId: "c1", vehicleType: "Motorcycle", fare: 2, arrivedAt: null, scheduledFor: null };
  const doc = dom.window.document;
  const button = (text) => [...doc.querySelectorAll("button")].find((b) => b.textContent.includes(text));
  const click = (text) => act(async () => { button(text).dispatchEvent(new dom.window.MouseEvent("click", { bubbles: true })); });

  let cancelled = 0;
  await act(async () => root.render(h(Cancel, { ride, role: "Customer", onCancelled: () => { cancelled++; } })));
  await click("rides.cancel");
  assert.match(doc.querySelector("dialog").textContent, /Cancelling now costs \$0\.50/);
  await click("Cancel and pay $0.50");
  assert.deepEqual(calls.at(-1), ["status", "r1", "Cancelled", undefined, { acceptFee: 0.5 }]);
  assert.equal(cancelled, 1);

  await act(async () => root.render(h(Pickup, { ride, onChange: () => {} })));
  await click("I've arrived");
  assert.deepEqual(calls.at(-1), ["arrive", "r1"]);
  const arrived = { ...ride, arrivedAt: new Date(now).toISOString() };
  now += 60_000;
  await act(async () => root.render(h(Pickup, { ride: arrived, onChange: () => {} })));
  assert.ok(button("Passenger didn't come").disabled, "The no-show button waits five minutes");
  assert.match(button("Passenger didn't come").textContent, /4:00/);
  now += 4 * 60_000;
  await act(async () => root.render(h(Pickup, { ride: { ...arrived }, onChange: () => {} })));
  await click("Passenger didn't come");
  await click("Confirm no-show · passenger pays $0.50");
  assert.deepEqual(calls.at(-1), ["status", "r1", "Cancelled", undefined, { reason: "no-show" }]);
});
