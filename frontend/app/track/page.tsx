"use client";

import { useEffect, useState } from "react";
import { Card, local, problem, stamp, useTask } from "@/components/Plus";

type Status = {
  kind: string;
  status: string;
  pickupLocation?: string;
  destination?: string;
  canChoose?: boolean;
  windowStart?: string;
  windowEnd?: string;
  until: string;
  location?: { latitude: number; longitude: number; updatedAt: string };
};

export default function Tracking() {
  const { api, run, message, busy } = useTask();
  const [info, setInfo] = useState<Status>();
  const [error, setError] = useState("");
  const [version, refresh] = useState(0);
  useEffect(() => {
    let active = true;
    async function read() {
      try {
        const status = await api.post<Status>("plus/track", { key: window.location.hash.slice(1) });
        if (active) {
          setInfo(status);
          setError("");
        }
      } catch (e) {
        if (active) {
          setInfo(undefined);
          setError(problem(e));
        }
      }
    }
    void read();
    const timer = setInterval(() => {
      if (!document.hidden) void read();
    }, 10000);
    function change() {
      refresh((n) => n + 1);
    }
    window.addEventListener("hashchange", change);
    return () => {
      active = false;
      clearInterval(timer);
      window.removeEventListener("hashchange", change);
    };
  }, [api, version]);
  return (
    <div className="mx-auto max-w-lg px-4 py-12">
      <Card title="Shared tracking">
        {error && <p role="alert">{error}</p>}
        {!info && !error && <p>Loading…</p>}
        {info && (
          <>
            <p className="text-xl font-bold text-brand">
              {info.kind} · {info.status}
            </p>
            {info.pickupLocation && (
              <p>
                {info.pickupLocation} → {info.destination}
              </p>
            )}
            {info.location ? (
              <a
                className="font-medium text-brand underline"
                rel="noreferrer"
                target="_blank"
                href={
                  "https://www.openstreetmap.org/?mlat=" +
                  info.location.latitude +
                  "&mlon=" +
                  info.location.longitude
                }
              >
                View shared position · {stamp(info.location.updatedAt)}
              </a>
            ) : (
              <p>No current position shared.</p>
            )}
            {info.windowStart && info.windowEnd && (
              <p>
                Preferred delivery · {stamp(info.windowStart)} – {stamp(info.windowEnd)}
              </p>
            )}
            {info.canChoose && (
              <form
                className="space-y-3"
                onSubmit={(e) => {
                  e.preventDefault();
                  const values = new FormData(e.currentTarget);
                  void run(async () => {
                    await api.post("plus/window", {
                      key: location.hash.slice(1),
                      start: local(String(values.get("start"))),
                      end: local(String(values.get("end"))),
                    });
                    refresh((n) => n + 1);
                    return "Preference saved. Arrival time is estimated.";
                  });
                }}
              >
                <h2 className="font-bold">Choose a delivery window</h2>
                <p className="text-sm">Phnom Penh time · at least 15 minutes. Changes close at pickup.</p>
                <label className="label">
                  From
                  <input name="start" type="datetime-local" className="input" required />
                </label>
                <label className="label">
                  Until
                  <input name="end" type="datetime-local" className="input" required />
                </label>
                <button className="btn-primary" disabled={busy}>
                  Save preference
                </button>
              </form>
            )}
            {message}
            <p className="text-sm text-muted">Link expires by {stamp(info.until)} · Refreshes every 10 seconds</p>
          </>
        )}
      </Card>
    </div>
  );
}
