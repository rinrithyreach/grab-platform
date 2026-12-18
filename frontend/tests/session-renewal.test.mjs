import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import ts from "typescript";

// Renewable sign-in: the refresh token is an HttpOnly cookie, so these tests check what the
// client sends (credentials, headers, user id) and how it reacts, using a mocked fetch.
const source = await readFile(new URL("../lib/api.ts", import.meta.url), "utf8");
const { outputText } = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext } });
const { createApiClient } = await import(`data:text/javascript;base64,${Buffer.from(outputText).toString("base64")}`);

const user = { id: "user-1", fullName: "Dara", phoneNumber: "+85512345678", role: "Customer" };
const later = (ms) => new Date(Date.now() + ms).toISOString();
const auth = (token, ms = 30 * 60_000) => ({ accessToken: token, expiresAt: later(ms), refreshExpiresAt: later(14 * 86_400_000), user });

function mockFetch(t, handler) {
  const calls = [];
  t.mock.method(globalThis, "fetch", async (url, options) => { calls.push({ url, ...options }); return handler(url, options, calls); });
  return calls;
}

test("sign-in sends cookies to its own origin and later requests still omit them", async (t) => {
  const calls = mockFetch(t, (url) => url.endsWith("/login") ? Response.json(auth("first")) : Response.json([]));
  const api = createApiClient("/backend");
  await api.login("012345678", "test-password");
  await api.myRides();
  assert.equal(calls[0].credentials, "same-origin");
  assert.equal(calls[0].headers["X-Auth-Cookie-Path"], "/backend/api/auth/session");
  assert.equal(calls[0].headers["X-Requested-With"], "XMLHttpRequest");
  assert.equal(calls[1].credentials, "omit");
  assert.equal(calls[1].headers["X-Auth-Cookie-Path"], undefined);
});

test("a token about to expire is renewed once before the request, even for parallel requests", async (t) => {
  const calls = mockFetch(t, (url) => url.endsWith("/session/refresh") ? Response.json(auth("renewed")) : Response.json([]));
  const api = createApiClient("/backend");
  api.restoreSession(auth("expiring", 30_000));
  let notified = 0;
  api.subscribeSession(() => notified++);
  await Promise.all([api.myRides(), api.myOrders()]);
  const refreshes = calls.filter((c) => c.url.endsWith("/session/refresh"));
  assert.equal(refreshes.length, 1);
  assert.equal(refreshes[0].credentials, "same-origin");
  assert.deepEqual(JSON.parse(refreshes[0].body), { userId: "user-1" });
  const privateCalls = calls.filter((c) => !c.url.includes("/session/"));
  assert.ok(privateCalls.every((c) => c.headers.Authorization === "Bearer renewed"));
  assert.equal(api.getSession().accessToken, "renewed");
  assert.equal(notified, 1);
});

test("a 401 renews the token and retries the request once", async (t) => {
  const calls = mockFetch(t, (url, options) => {
    if (url.endsWith("/session/refresh")) return Response.json(auth("renewed"));
    return options.headers.Authorization === "Bearer revoked" ? new Response(null, { status: 401 }) : Response.json([{ id: "ride" }]);
  });
  const api = createApiClient("/backend");
  api.restoreSession(auth("revoked"));
  assert.deepEqual(await api.myRides(), [{ id: "ride" }]);
  assert.equal(calls.length, 3);
  assert.equal(api.getSession().accessToken, "renewed");
});

test("a sign-in that can no longer be renewed signs out instead of looping", async (t) => {
  const calls = mockFetch(t, () => new Response(null, { status: 401 }));
  const api = createApiClient("/backend");
  api.restoreSession(auth("revoked"));
  await assert.rejects(api.myRides(), (e) => e.status === 401);
  assert.equal(api.getSession(), null);
  assert.equal(calls.filter((c) => c.url.endsWith("/session/refresh")).length, 1);
  assert.equal(calls.length, 2);
});

test("an early renewal refused by the server keeps the current token until it expires", async (t) => {
  mockFetch(t, (url) => url.endsWith("/session/refresh") ? new Response(null, { status: 401 }) : Response.json([]));
  const api = createApiClient("/backend");
  api.restoreSession(auth("still-valid", 30_000));
  await api.myRides();
  assert.equal(api.getSession().accessToken, "still-valid");
  assert.equal(api.getSession().refreshExpiresAt, undefined);
});

test("logout also ends the renewable sign-in on the server", async (t) => {
  const calls = mockFetch(t, () => new Response(null, { status: 204 }));
  const api = createApiClient("/backend");
  api.restoreSession(auth("token"));
  api.logout();
  assert.equal(api.getSession(), null);
  assert.equal(calls.length, 1);
  assert.match(calls[0].url, /\/backend\/api\/auth\/session\/logout$/);
  assert.equal(calls[0].credentials, "same-origin");
  assert.deepEqual(JSON.parse(calls[0].body), { userId: "user-1" });
});

test("resume continues a sign-in only when nothing else signed in meanwhile", async (t) => {
  let release;
  const calls = mockFetch(t, (url) => url.endsWith("/session/refresh")
    ? new Promise((resolve) => { release = () => resolve(Response.json(auth("resumed"))); })
    : Response.json(auth("new-tab")));
  const api = createApiClient("/backend");
  assert.equal((await api.resume()).id, "user-1");
  assert.match(calls[0].url, /\/session\/resume$/);
  api.logout();

  const pending = api.resume("user-1");
  await api.login("098765432", "password-123");
  release();
  assert.equal(await pending, null);
  assert.equal(api.getSession().accessToken, "new-tab");
});
