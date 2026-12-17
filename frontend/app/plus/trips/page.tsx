"use client";

import { useState } from "react";
import Link from "next/link";
import { PLACES } from "@/lib/places";
import { Card, grid, local, row, Share, stamp, usd, useFeed, useTask } from "@/components/Plus";

type Price = { km: number; minutes: number; road: boolean; percent: number; fare: number };
type Trip = {
  id: string;
  pickupLocation: string;
  destination: string;
  status: string;
  waypoints?: string;
  scheduledFor?: string;
  pin?: string;
  pool: boolean;
  matched: boolean;
  guest: boolean;
  share: number;
  fare: number;
  tripMinutes?: number;
  roadKm?: number;
  multiplier?: number;
  location?: { latitude: number; longitude: number; updatedAt: string };
};

export default function Trips() {
  const [stops, setStops] = useState([0, 1]);
  const [vehicle, setVehicle] = useState("Classic");
  const [pool, setPool] = useState(false);
  const [road, setRoad] = useState(false);
  const [start, setStart] = useState("");
  const [count, setCount] = useState(1);
  const [weekly, setWeekly] = useState(false);
  const [price, setPrice] = useState<Price>();
  const feed = useFeed<Trip[]>("trips", 6000);
  const { api, run, busy, message } = useTask();
  const plan = {
    stops: stops.map((i) => PLACES[i]),
    vehicle,
    pool,
    road,
    start: local(start),
    count: start ? count : 1,
    weekly,
  };
  return (
    <div className={grid}>
      <Card title="Plan your route">
        <fieldset disabled={busy} className="space-y-3" onChange={() => setPrice(undefined)}>
          {stops.map((id, index) => (
            <div key={index} className={row}>
              <label className="label flex-1">
                {!index ? "Pickup" : index === stops.length - 1 ? "Destination" : "Stop " + index}
                <select
                  className="input"
                  value={id}
                  onChange={(e) => setStops(stops.map((s, i) => (i === index ? +e.target.value : s)))}
                >
                  {PLACES.map((p, i) => (
                    <option key={p.name} value={i}>
                      {p.name}
                    </option>
                  ))}
                </select>
              </label>
              {index > 0 && index < stops.length - 1 && (
                <button
                  className="text-sm text-brand"
                  onClick={() => {
                    setStops(stops.filter((_, i) => i !== index));
                    setPrice(undefined);
                  }}
                >
                  Remove
                </button>
              )}
            </div>
          ))}
          {!pool && stops.length < 5 && (
            <button
              className="btn-outline"
              onClick={() => {
                setPrice(undefined);
                setStops([...stops.slice(0, -1), PLACES.findIndex((_, i) => !stops.includes(i)), stops.at(-1)!]);
              }}
            >
              + Add stop
            </button>
          )}
          <label className="label">
            Vehicle
            <select disabled={pool} className="input" value={vehicle} onChange={(e) => setVehicle(e.target.value)}>
              {["Classic", "Rickshaw", "Motorcycle"].map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
          <label className="block text-sm">
            <input type="checkbox" checked={road} onChange={(e) => setRoad(e.target.checked)} /> Use road routing ·
            sends stops to OSRM
          </label>
          {!start && stops.length === 2 && (
            <label className="block text-sm">
              <input
                type="checkbox"
                checked={pool}
                onChange={(e) => {
                  setPool(e.target.checked);
                  setVehicle("Classic");
                }}
              />{" "}
              Share a Classic with one passenger on this route
            </label>
          )}
          {pool ? (
            <p className="text-sm text-muted">
              Matches an identical pending trip. Split the fare in cash when matched. Otherwise you pay the full
              fare. The first rider controls cancellation.
            </p>
          ) : (
            <>
              <label className="label">
                First pickup · Phnom Penh time (optional)
                <input
                  className="input"
                  type="datetime-local"
                  value={start}
                  onChange={(e) => setStart(e.target.value)}
                />
              </label>
              {start && (
                <div className={row}>
                  <label>
                    Trips
                    <select className="input" value={count} onChange={(e) => setCount(+e.target.value)}>
                      {[1, 2, 3, 4, 5, 6, 7].map((n) => (
                        <option key={n}>{n}</option>
                      ))}
                    </select>
                  </label>
                  <label>
                    Repeat
                    <select
                      value={weekly ? "weekly" : "daily"}
                      onChange={(e) => setWeekly(e.target.value === "weekly")}
                      className="input"
                    >
                      <option value="daily">Daily</option>
                      <option value="weekly">Weekly</option>
                    </select>
                  </label>
                </div>
              )}
            </>
          )}
        </fieldset>
        {price && (
          <div className="space-y-1 rounded-xl bg-brand-soft p-4">
            <p className="text-xl font-bold">
              {usd(price.fare * plan.count)} · {plan.count} trip(s)
            </p>
            <p>
              {price.km.toFixed(2)} km · {price.minutes} min ·{" "}
              {price.road ? "Road route" : road ? "Road unavailable, direct estimate" : "Direct estimate"}
            </p>
            <p className="text-sm">
              {price.percent / 100}× pricing · {usd(price.fare)} per trip, including peak and demand adjustments
            </p>
          </div>
        )}
        <button
          disabled={busy}
          className="btn-primary w-full"
          onClick={() =>
            run(async () => {
              if (!price) {
                setPrice(await api.post<Price>("plus/estimate", plan));
                return;
              }
              try {
                const result = await api.post<{ matched: boolean }>("plus/trips", { ...plan, confirm: price.fare });
                feed.refresh();
                return result.matched
                  ? "Matched. Check your split fare."
                  : "Booked. Your PIN appears when a driver accepts.";
              } finally {
                setPrice(undefined);
              }
            })
          }
        >
          {busy ? "Please wait…" : price ? "Confirm booking" : "Check fare"}
        </button>
        {message}
      </Card>
      <Card title="Your trips">
        <Link className="font-semibold text-brand" href="/rides">
          Open live ride tracking →
        </Link>
        {feed.status}
        {feed.data?.length === 0 && <p>No rides yet.</p>}
        {feed.data?.map((t) => (
          <article className="space-y-2 border-t border-border pt-4" key={t.id}>
            <p className="font-semibold">
              {[t.pickupLocation, t.waypoints, t.destination].filter(Boolean).join(" → ")}
            </p>
            <p>
              {t.status} · {usd(t.share)}{" "}
              {t.matched ? "your share of " + usd(t.fare) : t.pool ? "· Shared request" : ""}
            </p>
            {t.scheduledFor && <p>{stamp(t.scheduledFor)}</p>}
            {t.tripMinutes && (
              <p className="text-sm text-muted">
                {t.roadKm ? t.roadKm + " km by road" : "Direct estimate"} · {t.tripMinutes} min ·{" "}
                {(t.multiplier ?? 100) / 100}×
              </p>
            )}
            {t.location && (
              <a
                className="block text-brand underline"
                target="_blank"
                rel="noreferrer"
                href={
                  "https://www.openstreetmap.org/?mlat=" + t.location.latitude + "&mlon=" + t.location.longitude
                }
              >
                Driver location · {stamp(t.location.updatedAt)}
              </a>
            )}
            {t.pin && <p className="rounded-xl bg-brand-soft p-3 font-bold text-brand">Pickup PIN · {t.pin}</p>}
            {t.guest && t.status === "Pending" && (
              <button
                className="btn-outline"
                disabled={busy}
                onClick={() =>
                  run(async () => {
                    await api.post("plus/leave/" + t.id);
                    feed.refresh();
                    return "Left match.";
                  })
                }
              >
                Leave match
              </button>
            )}
            {!t.guest && ["Pending", "Accepted", "InProgress"].includes(t.status) && (
              <Share kind="ride" id={t.id} />
            )}
          </article>
        ))}
      </Card>
    </div>
  );
}
