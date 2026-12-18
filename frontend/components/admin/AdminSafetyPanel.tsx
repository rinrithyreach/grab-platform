"use client";

import { useEffect, useState } from "react";
import type { AdminSafetyAlert } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useAdminT } from "@/lib/admin-i18n";
import { refreshWhileVisible } from "@/lib/visible-refresh";

const when = (value: string | null) => value ? new Date(value).toLocaleString("en-GB", { day: "2-digit", month: "short", hour: "2-digit", minute: "2-digit", timeZone: "Asia/Phnom_Penh" }) : "—";

/** SOS alerts raised from rides. Open alerts come first; staff acknowledge them, then resolve them with a note. */
export default function AdminSafetyPanel({ manage }: { manage: boolean }) {
  const { api } = useAuth();
  const { a } = useAdminT();
  const [all, setAll] = useState(false);
  const [alerts, setAlerts] = useState<AdminSafetyAlert[] | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState<string | null>(null);
  const [revision, setRevision] = useState(0);

  useEffect(() => refreshWhileVisible(async (signal) => {
    try { const rows = await api.adminSafety(all, signal); if (!signal.aborted) { setAlerts(rows); setError(""); } }
    catch (err) { if (!signal.aborted) setError(err instanceof Error ? err.message : a("Something went wrong. Please try again.")); }
  }, 10_000), [a, all, api, revision]);

  async function handle(alert: AdminSafetyAlert, action: "acknowledge" | "resolve") {
    const note = action === "resolve" ? window.prompt(a("How was this alert resolved?"))?.trim() : undefined;
    if (action === "resolve" && !note) return;
    setBusy(alert.id);
    setError("");
    try { await api.handleSafetyAlert(alert.id, action, note); setRevision((v) => v + 1); }
    catch (err) { setError(err instanceof Error ? err.message : a("Something went wrong. Please try again.")); }
    finally { setBusy(null); }
  }

  const open = alerts?.filter((x) => x.status === "Open").length ?? 0;
  return <section className="admin-panel mb-5 space-y-3 p-5" aria-labelledby="safety-alerts-title">
    <header className="flex flex-wrap items-center gap-3">
      <h2 id="safety-alerts-title" className="mr-auto text-lg font-bold">
        {a("SOS alerts")} {open > 0 && <span className="admin-status danger">{open} {a("open")}</span>}
      </h2>
      <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> {a("Include resolved")}</label>
    </header>
    {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{error}</p>}
    {alerts === null && !error && <p role="status">{a("Loading workspace data…")}</p>}
    {alerts?.length === 0 && <p>{a("No SOS alerts.")}</p>}
    {alerts?.map((alert) => {
      const map = alert.latitude !== null && alert.longitude !== null ? `https://www.openstreetmap.org/?mlat=${alert.latitude}&mlon=${alert.longitude}#map=17/${alert.latitude}/${alert.longitude}` : null;
      const tone = alert.status === "Open" ? "danger" : alert.status === "Acknowledged" ? "warning" : "success";
      return <article key={alert.id} className="space-y-2 border-t border-border pt-3">
        <div className="flex flex-wrap items-center gap-2">
          <span className={`admin-status ${tone}`}>{a(alert.status)}</span>
          <strong>{a(alert.reporterRole === "Customer" ? "Passenger" : alert.reporterRole)} · {alert.reporter.name}</strong>
          {alert.reporter.phone && <a className="underline" href={`tel:${alert.reporter.phone}`}>{alert.reporter.phone}</a>}
          <span className="text-sm text-muted">{when(alert.createdAt)}{alert.updatedAt !== alert.createdAt && ` · ${a("updated")} ${when(alert.updatedAt)}`}</span>
        </div>
        {alert.message && <p className="break-words">“{alert.message}”</p>}
        <p className="text-sm">{a("Ride")} #{alert.rideId.slice(0, 8)} · {a(alert.ride.status)} · {alert.ride.pickupLocation} → {alert.ride.destination}</p>
        <p className="text-sm">
          {alert.passenger && <>{a("Passenger")}: {alert.passenger.name} {alert.passenger.phone && <a className="underline" href={`tel:${alert.passenger.phone}`}>{alert.passenger.phone}</a>} · </>}
          {alert.driver ? <>{a("Driver")}: {alert.driver.name} {alert.driver.phone && <a className="underline" href={`tel:${alert.driver.phone}`}>{alert.driver.phone}</a>}</> : a("No driver assigned")}
        </p>
        {alert.reporterContact && <p className="text-sm">{a("Emergency contact")}: {alert.reporterContact.name} <a className="underline" href={`tel:${alert.reporterContact.phone}`}>{alert.reporterContact.phone}</a></p>}
        <p className="text-sm">
          {map ? <a className="underline" href={map} target="_blank" rel="noreferrer">{a("Reported location")}{alert.accuracy !== null && ` (±${Math.round(alert.accuracy)} m)`}</a> : a("No location shared")}
          {alert.ride.driverLocation && <> · {a("Driver location")} {when(alert.ride.driverLocation.updatedAt)}</>}
        </p>
        {alert.handledByName && <p className="text-sm text-muted">{a(alert.status)} · {alert.handledByName} · {when(alert.handledAt)}{alert.note && ` · ${alert.note}`}</p>}
        {manage && alert.status !== "Resolved" && <div className="flex flex-wrap gap-2">
          {alert.status === "Open" && <button className="admin-button" disabled={busy === alert.id} onClick={() => void handle(alert, "acknowledge")}>{a("Acknowledge")}</button>}
          <button className="admin-button" disabled={busy === alert.id} onClick={() => void handle(alert, "resolve")}>{a("Resolve")}</button>
        </div>}
      </article>;
    })}
  </section>;
}
