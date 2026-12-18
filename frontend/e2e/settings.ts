import { randomBytes, randomUUID } from "node:crypto";

/**
 * Settings shared by playwright.config.ts and the global setup. Playwright loads the config again in every worker,
 * so values picked at random are saved in the environment once and inherited from there.
 */
const env = process.env;
env.GRAB_E2E_DATABASE ??= `GrabPlatformE2E_${randomUUID().replaceAll("-", "")}`;
env.GRAB_E2E_JWT_KEY ??= randomBytes(48).toString("base64");
env.GRAB_E2E_OWNER_PASSWORD ??= `Owner-${randomBytes(12).toString("hex")}`;
env.GRAB_E2E_ADMIN_PASSWORD ??= `Admin-${randomBytes(12).toString("hex")}`;
export const TEST_ADMIN = { email: "operations@example.test", password: env.GRAB_E2E_ADMIN_PASSWORD };

export const API_PORT = 5100;
export const WEB_PORT = 3100;
export const API_URL = `http://127.0.0.1:${API_PORT}`;
export const WEB_URL = `http://127.0.0.1:${WEB_PORT}`;
export const DATABASE = env.GRAB_E2E_DATABASE;
export const JWT_KEY = env.GRAB_E2E_JWT_KEY;
/** Password of the sample restaurant owners (+85510900001 to +85510900006) in this run. */
export const OWNER_PASSWORD = env.GRAB_E2E_OWNER_PASSWORD;

/**
 * GRAB_E2E_SQL_CONNECTION: a server and login without a database (CI uses a SQL login).
 * Otherwise Windows sign-in to GRAB_E2E_SQL_SERVER (default localhost).
 */
const base = env.GRAB_E2E_SQL_CONNECTION?.trim().replace(/;+$/, "")
  || `Server=${env.GRAB_E2E_SQL_SERVER ?? "localhost"};Trusted_Connection=True;TrustServerCertificate=True`;
if (/(^|;)\s*(database|initial catalog)\s*=/i.test(base)) throw new Error("GRAB_E2E_SQL_CONNECTION must not name a database; each run creates its own.");
export const CONNECTION = `${base};Database=${DATABASE}`;
