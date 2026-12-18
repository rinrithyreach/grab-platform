import { execFileSync } from "node:child_process";
import { join } from "node:path";
import { tmpdir } from "node:os";
import { API_URL, CONNECTION, DATABASE, JWT_KEY, OWNER_PASSWORD, TEST_ADMIN } from "./settings";

/** Runs after both servers are up: waits for the sample restaurants, and drops the database when the run ends. */
export default async function globalSetup() {
  const drop = () => {
    if (process.env.GRAB_E2E_KEEP_DATABASE) {
      console.log(`Kept database ${DATABASE}.`);
      return;
    }
    // ROLLBACK IMMEDIATE closes the API's connections; the API is stopped right after.
    execFileSync("dotnet", ["run", join(__dirname, "drop-database.cs"), "--", CONNECTION], { stdio: "inherit" });
  };
  try {
    const deadline = Date.now() + 120_000;
    for (;;) {
      const response = await fetch(`${API_URL}/api/merchants/stores?service=GrabFood`).catch(() => null);
      if (response?.ok && (await response.json()).length >= 6) break;
      if (Date.now() > deadline) throw new Error("The sample restaurants were not seeded within two minutes.");
      await new Promise((resolve) => setTimeout(resolve, 1000));
    }
    if (!/^GrabPlatformE2E_[0-9a-f]{32}$/.test(DATABASE)) throw new Error("Expected a disposable E2E database.");
    const api = join(tmpdir(), "grab-e2e-api", "bin", "Grab.Api", "debug", "Grab.Api.dll");
    execFileSync("dotnet", [api, "--provision-admin-stdin"], {
      cwd: join(__dirname, "..", "..", "backend"), input: JSON.stringify(TEST_ADMIN),
      env: { ...process.env, ASPNETCORE_ENVIRONMENT: "Development", ConnectionStrings__DefaultConnection: CONNECTION, Jwt__SigningKey: JWT_KEY },
    });
    // The sample restaurants keep their real opening hours. Their owners open them around the clock here,
    // as a merchant would in the dashboard, so results do not depend on the time of day.
    for (let n = 1; n <= 6; n++) {
      const login = await fetch(`${API_URL}/api/merchants/login`, {
        method: "POST", headers: { "content-type": "application/json" },
        body: JSON.stringify({ phoneNumber: `+8551090000${n}`, password: OWNER_PASSWORD }),
      });
      if (!login.ok) throw new Error(`Sample owner ${n} could not sign in (${login.status}).`);
      const headers = { authorization: `Bearer ${(await login.json()).accessToken}`, "content-type": "application/json" };
      const { profile } = await (await fetch(`${API_URL}/api/merchants/me`, { headers })).json();
      const update = await fetch(`${API_URL}/api/merchants/me`, { method: "PATCH", headers, body: JSON.stringify({ ...profile, openingHours: "" }) });
      if (!update.ok) throw new Error(`Sample restaurant ${n} could not be opened (${update.status}: ${await update.text()}).`);
    }
  } catch (error) {
    drop();
    throw error;
  }
  return drop;
}
