"use client";

import "leaflet/dist/leaflet.css";
import { useEffect, useMemo, useRef, useState } from "react";
import type { Map as LeafletMap } from "leaflet";
import { PLACES, distanceKm } from "@/lib/places";
import { useT } from "@/lib/i18n";
import { useResource } from "./Workspace";

type Cell = { lat: number; lng: number; food: number; rides: number };
type Demand = { cells: Cell[]; unmapped: number; at: string; includeRides: boolean };
const color = (n: number) => n >= 5 ? "#dc2626" : n >= 2 ? "#d97706" : "#059669";

function HeatLayer({ cells }: { cells: (Cell & { count: number })[] }) {
  const { pick } = useT();
  const container = useRef<HTMLDivElement>(null);
  const map = useRef<LeafletMap | null>(null);
  const [failed, setFailed] = useState(false);
  const [reset, setReset] = useState(0);
  const fitted = useRef(false);
  function area(cell: Cell) {
    const point = { ...cell, name: "", km: "" };
    const nearest = PLACES.reduce((best, candidate) =>
      distanceKm(point, candidate) < distanceKm(point, best) ? candidate : best);
    return distanceKm(point, nearest) <= 2.5
      ? pick("Near " + nearest.name, "ជិត " + nearest.km)
      : cell.lat.toFixed(2) + ", " + cell.lng.toFixed(2);
  }
  useEffect(() => {
    let active = true;
    let observer: ResizeObserver | undefined;
    import("leaflet").then(L => {
      if (!active || !container.current) return;
      const instance = L.map(container.current, { scrollWheelZoom: false }).setView([11.56, 104.92], 12);
      map.current = instance;
      L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        maxZoom: 18, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
      }).on("tileerror", () => { if (active) setFailed(true); }).addTo(instance);
      observer = new ResizeObserver(() => instance.invalidateSize());
      observer.observe(container.current);
    }).catch(() => { if (active) setFailed(true); });
    return () => {
      active = false;
      observer?.disconnect();
      map.current?.remove();
      map.current = null;
      fitted.current = false;
    };
  }, [reset]);

  useEffect(() => {
    let active = true;
    let clear: (() => void) | undefined;
    import("leaflet").then(L => {
      const instance = map.current;
      if (!instance || !active || !cells.length) return;
      const layer = L.layerGroup().addTo(instance);
      for (const c of cells) {
        const point: [number, number] = [c.lat, c.lng];
        const fillColor = color(c.count);
        for (const [radius, opacity] of [[990, 0.14], [735, 0.23], [490, 0.47]]) {
          L.circle(point, { radius, stroke: false, fillColor, fillOpacity: opacity, interactive: false }).addTo(layer);
        }
        L.marker(point, { icon: L.divIcon({ className: "", iconSize: [30, 30],
          html: `<span style="display:grid;place-items:center;width:30px;height:30px;border:2px solid white;border-radius:50%;color:white;background:${fillColor};font-weight:700">${c.count}</span>` }),
          title: String(c.count) }).bindTooltip(`GrabRide ${c.rides} · GrabFood ${c.food}`).addTo(layer);
      }
      if (!fitted.current) {
        instance.fitBounds(L.latLngBounds(cells.map(c => [c.lat, c.lng])), { padding: [32, 32], maxZoom: 13 });
        fitted.current = true;
      }
      clear = () => layer.remove();
    }).catch(() => { if (active) setFailed(true); });
    return () => { active = false; clear?.(); };
  }, [cells, reset]);

  return <>
    <div className="relative isolate h-64 overflow-hidden rounded-xl bg-brand-soft" ref={container}
      aria-label={pick("Pickup demand by area", "តម្រូវការតាមតំបន់")} />
    <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
      <div className="flex gap-3">{[1, 2, 5].map((n, i) =>
        <span className="flex items-center gap-1" key={n}><span className="size-2.5 rounded-full" style={{ backgroundColor: color(n) }} />{["1", "2–4", "5+"][i]}</span>)}</div>
      <button type="button" className="font-semibold text-brand underline" onClick={() => { setFailed(false); setReset(r => r + 1); }}>
        {failed ? pick("Retry map", "សាកល្បងម្ដងទៀត") : pick("Fit all areas", "បង្ហាញគ្រប់តំបន់")}
      </button>
    </div>
    <div className="grid gap-1">
      {cells.slice(0, 3).map(c => <button key={c.lat + "/" + c.lng} type="button"
        className="flex w-full items-center justify-between gap-2 rounded-lg bg-background px-3 py-2 text-left text-xs hover:bg-brand-soft"
        onClick={() => map.current?.setView([c.lat, c.lng], 13)}>
        <span className="font-semibold">{area(c)}</span>
        <span className="text-right text-muted">{[c.rides ? "GrabRide " + c.rides : "", c.food ? "GrabFood " + c.food : ""].filter(Boolean).join(" · ")}</span>
      </button>)}
    </div>
    {failed && <p className="text-xs" role="status">{pick("Some map tiles are unavailable. Area counts are still live.", "ផែនទីមិនពេញលេញ។ ចំនួននៅតែធ្វើបច្ចុប្បន្នភាព។")}</p>}
  </>;
}

export default function DemandMap() {
  const { pick, dateLocale } = useT();
  const { data, notice } = useResource<Demand>("driver-jobs/demand", 15000);
  const [filter, setFilter] = useState<"all" | "rides" | "food">("all");
  const cells = useMemo(() => (data?.cells ?? []).map(c => ({ ...c, count: filter === "all" ? c.rides + c.food : c[filter] }))
    .filter(c => c.count > 0).sort((a, b) => b.count - a.count), [data, filter]);
  const unmapped = filter === "rides" ? 0 : data?.unmapped ?? 0;
  return <section className="card mb-5 space-y-3 p-5">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 className="font-bold">{pick("Live pickup demand", "តម្រូវការទទួលការងារផ្ទាល់")}</h2>
      {data && <span className="text-xs text-muted">{new Date(data.at).toLocaleTimeString(dateLocale)} · {pick("Updates every 15s", "ធ្វើបច្ចុប្បន្នភាពរៀងរាល់ ១៥ វិនាទី")}</span>}
    </div>
    {notice}
    {data && <>
      <div className="flex flex-wrap items-center gap-2">
        {(["all", "rides", "food"] as const).filter(f => data.includeRides || f !== "rides").map(f =>
          <button type="button" key={f} aria-pressed={f === filter} onClick={() => setFilter(f)}
            className={"rounded-full border border-border px-3 py-1 text-xs font-bold " + (filter === f ? "bg-brand text-white" : "")}>
            {f === "all" ? pick("All", "ទាំងអស់") : f === "rides" ? "GrabRide" : "GrabFood"}
          </button>)}
        <strong className="ml-auto text-sm">{cells.reduce((n, c) => n + c.count, unmapped)} {pick("waiting", "កំពុងរង់ចាំ")}</strong>
      </div>
      {cells.length > 0 ? <HeatLayer key={filter} cells={cells} /> : <p className="rounded-xl bg-brand-soft p-4 text-sm">{pick("No pickups to map right now.", "មិនមានការងារលើផែនទីទេ។")}</p>}
      <p className="text-xs text-muted">{pick("Open requests in approximate 2 km areas.", "សំណើក្នុងតំបន់ប្រហែល ២ គីឡូម៉ែត្រ។")}
        {unmapped > 0 && " " + pick(`${unmapped} without a pickup pin.`, `${unmapped} គ្មានទីតាំងទទួល។`)}</p>
    </>}
  </section>;
}
