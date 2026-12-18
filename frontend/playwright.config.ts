import { defineConfig, devices } from "@playwright/test";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { API_URL, CONNECTION, JWT_KEY, OWNER_PASSWORD, WEB_PORT, WEB_URL } from "./e2e/settings";

/**
 * Browser tests against the real API and a throwaway SQL Server database, dropped when the run ends.
 * The API listens on 5100 and the site on 3100, built into .next-e2e, so a normal dev setup keeps running.
 *
 *   npm run e2e                     Windows sign-in to SQL Server on localhost (set GRAB_E2E_SQL_SERVER to change)
 *   GRAB_E2E_SQL_CONNECTION="Server=localhost,1433;User ID=sa;Password=...;TrustServerCertificate=True" npm run e2e
 *   E2E_SKIP_BUILD=1                reuse the last .next-e2e build
 *   GRAB_E2E_KEEP_DATABASE=1        keep the database to look at afterwards
 */
const apiBuild = join(tmpdir(), "grab-e2e-api");
const apiDll = join(apiBuild, "bin", "Grab.Api", "debug", "Grab.Api.dll");
const start = `npx next start -p ${WEB_PORT} -H 127.0.0.1`;

export default defineConfig({
  testDir: "e2e",
  globalSetup: "./e2e/global-setup.ts",
  // The tests share one database and the API's per-address rate limits.
  workers: 1,
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: { baseURL: WEB_URL, trace: "retain-on-failure", screenshot: "only-on-failure" },
  projects: [
    { name: "desktop", use: { ...devices["Desktop Chrome"] } },
    { name: "mobile", use: { ...devices["Pixel 7"] } },
  ],
  webServer: [
    {
      // Built outside the repository so a running `dotnet run` (which locks backend/bin) is not disturbed.
      command: `dotnet build --artifacts-path "${apiBuild}" -nologo -v q && dotnet "${apiDll}" --urls ${API_URL}`,
      cwd: "../backend",
      url: `${API_URL}/health`,
      timeout: 300_000,
      reuseExistingServer: false,
      stdout: "ignore",
      stderr: "pipe",
      env: {
        ASPNETCORE_ENVIRONMENT: "Development",
        ConnectionStrings__DefaultConnection: CONNECTION,
        Database__MigrateOnStartup: "true",
        SampleCatalog__SeedOnStartup: "true",
        SampleCatalog__OwnerPassword: OWNER_PASSWORD,
        // No paid model calls: the assistant tests check the on-device fallback.
        Assistant__Enabled: "false",
        Jwt__SigningKey: JWT_KEY,
        Cors__Origins__0: WEB_URL,
      },
    },
    {
      command: process.env.E2E_SKIP_BUILD ? start : `npx next build && ${start}`,
      url: WEB_URL,
      timeout: 600_000,
      reuseExistingServer: false,
      stdout: "ignore",
      stderr: "pipe",
      env: { API_PROXY_URL: API_URL, NEXT_DIST_DIR: ".next-e2e", NEXT_TELEMETRY_DISABLED: "1" },
    },
  ],
});
