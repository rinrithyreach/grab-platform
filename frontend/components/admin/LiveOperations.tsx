"use client";

import "leaflet/dist/leaflet.css";
import Link from "next/link";
import { useEffect, useMemo, useRef, useState } from "react";
import type { Map as LeafletMap } from "leaflet";
import { useAdminT } from "@/lib/admin-i18n";
import { useResource } from "../Workspace";
import AdminIcon from "./AdminIcon";

const layers = {
  rides: { name: "GrabRide", color: "#2563eb", icon: "rides" },
  orders: { name: "GrabFood", color: "#008660", icon: "orders" },
  deliveries: { name: "GrabExpress", color: "#8352c7", icon: "deliveries" },
  drivers: { name: "Available drivers", color: "#0e7490", icon: "drivers" },
  alerts: { name: "SOS alerts", color: "#c52f48", icon: "shield" },
};
type Layer = keyof typeof layers;
type Entry = {
  id: string; layer: Layer; status: string; source: string;
  lat: number | null; lng: number | null; delayed: boolean; issue: boolean;
  offered: boolean; arrivalAt: string | null;
};
type Report = { traffic: "Normal" | "Busy" | "Heavy"; rain: boolean; until: string };
type Feed = { at: string; layers: Layer[]; limited: Layer[]; items: Entry[]; conditions: Report | null };
const area = (item: Entry) => item.lat == null || item.lng == null ? "" : item.lat + "/" + item.lng;
const tone = (item: Entry) => item.issue ? "#c52f48" : item.delayed ? "#b45309" : layers[item.layer].color;
const path = "admin/live-operations";

function CityMap({ rows, selected, select }: { rows: Entry[]; selected: string; select: (id: string) => void }) {
  const { a } = useAdminT();
  const container = useRef<HTMLDivElement>(null);
  const map = useRef<LeafletMap | null>(null);
  const [failed, setFailed] = useState(false);
  const [reload, setReload] = useState(0);
  const fitted = useRef(false);
  useEffect(() => {
    let active = true;
    let observer: ResizeObserver | undefined;
    import("leaflet").then(L => {
      if (!active || !container.current) return;
      const view = L.map(container.current, { scrollWheelZoom: false }).setView([11.56, 104.92], 12);
      map.current = view;
      L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        maxZoom: 17, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
      }).on("tileerror", () => { if (active) setFailed(true); }).addTo(view);
      observer = new ResizeObserver(() => view.invalidateSize());
      observer.observe(container.current);
    }).catch(() => { if (active) setFailed(true); });
    return () => {
      active = false;
      observer?.disconnect();
      map.current?.remove();
      map.current = null;
      fitted.current = false;
    };
  }, [reload]);

  useEffect(() => {
    let active = true;
    let cleanup: (() => void) | undefined;
    import("leaflet").then(L => {
      const view = map.current;
      if (!active || !view) return;
      const group = L.layerGroup().addTo(view);
      cleanup = () => group.remove();
      const locations = new Map<string, Entry[]>();
      for (const row of rows) {
        const key = area(row);
        if (!key) continue;
        const here = locations.get(key) ?? [];
        here.push(row);
        locations.set(key, here);
      }
      const points: [number, number][] = [];
      for (const [key, items] of locations) {
        const first = items[0];
        const point: [number, number] = [first.lat!, first.lng!];
        points.push(point);
        const title = items.length > 1 ? a("{n} records in this area", { n: items.length }) :
          a(layers[first.layer].name) + " · " + a(first.status);
        const dot = document.createElement("span");
        dot.className = "grid size-9 place-items-center rounded-full border-[3px] border-white font-bold text-white shadow-md";
        dot.style.backgroundColor = tone(first);
        if (selected === key) dot.style.outline = "3px solid #172e3f";
        dot.textContent = items.length > 1 ? String(items.length) : first.issue || first.delayed ? "!" : layers[first.layer].name.replace("Grab", "")[0];
        const tooltip = document.createElement("span");
        tooltip.textContent = title;
        L.marker(point, { title, alt: title, icon: L.divIcon({ className: "", html: dot, iconSize: [36, 36] }) })
          .bindTooltip(tooltip).on("click", () => select(key)).addTo(group);
      }
      if (!fitted.current && points.length) {
        view.fitBounds(L.latLngBounds(points), { padding: [35, 35], maxZoom: 14, animate: false });
        fitted.current = true;
      }
    }).catch(() => { if (active) setFailed(true); });
    return () => { active = false; cleanup?.(); };
  }, [a, rows, selected, select, reload]);

  useEffect(() => {
    if (!selected) return;
    const [lat, lng] = selected.split("/").map(Number);
    map.current?.setView([lat, lng], 15);
  }, [selected]);

  return <div className="min-w-0">
    <div ref={container} className="relative isolate h-72 rounded-xl bg-brand-soft sm:h-[435px]" aria-label={a("Operations map")} />
    <div className="mt-3 flex flex-wrap items-center justify-between gap-2 text-xs text-muted">
      <p>{a("Approximate locations · 550 m areas")}</p>
      <button type="button" className="font-bold text-brand underline" onClick={() => {
        select(""); setFailed(false); setReload(n => n + 1);
      }}>{a(failed ? "Retry map" : "Fit all areas")}</button>
    </div>
    {failed && <p role="status" className="mt-2 text-xs text-muted">{a("Map tiles unavailable. Use the live list below.")}</p>}
  </div>;
}

export default function LiveOperations({ manage, revision }: { manage: boolean; revision: number }) {
  const { a, locale } = useAdminT();
  const { data, notice, post, busy } = useResource<Feed>(path + "?refresh=" + revision, 5000);
  const [layer, setLayer] = useState<Layer | "all">("all");
  const [flagged, setFlagged] = useState(false);
  const [areaKey, choose] = useState("");
  const rows = useMemo(() => (data?.items ?? []).filter(row =>
    (layer === "all" || row.layer === layer) && (!flagged || row.delayed || row.issue)), [data, layer, flagged]);
  const selected = areaKey && rows.some(row => area(row) === areaKey) ? areaKey : "";
  const queue = selected ? rows.filter(row => area(row) === selected) : rows;
  const time = (value: string) => new Date(value).toLocaleTimeString(locale, {
    hour: "2-digit", minute: "2-digit", second: "2-digit", timeZone: "Asia/Phnom_Penh",
  });
  if (!data) return notice;
  const report = data.conditions;
  const focus = (next: Layer | "all") => { setLayer(next); choose(""); };
  return <div className="space-y-5">
    <section className="admin-panel space-y-4 p-4 sm:p-5">
      <header className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="flex items-center gap-2 font-bold"><span className="size-2 rounded-full bg-emerald-500" />{a("Operations map")}</h2>
        <p className="text-xs text-muted">{a("Updated every 5 seconds")} · {time(data.at)}</p>
      </header>
      <div className="flex flex-wrap gap-2">
        {(["all", ...data.layers] as const).map(key => {
          const info = key === "all" ? null : layers[key];
          return <button key={key} type="button" aria-pressed={layer === key} onClick={() => focus(key)}
            className={"flex items-center gap-2 rounded-lg border px-3 py-2 text-xs font-semibold " +
              (layer === key ? "border-brand bg-brand-soft text-brand-strong" : "border-border hover:bg-brand-soft")}>
            {info && <span className="size-2.5 rounded-full" style={{ backgroundColor: info.color }} />}
            {a(info?.name ?? "All services")}
            <strong className="tabular-nums">{key === "all" ? data.items.length : data.items.filter(i => i.layer === key).length}</strong>
          </button>;
        })}
      </div>
      <div className="grid gap-4 xl:grid-cols-[minmax(0,1fr)_320px]">
        <CityMap key={layer + String(flagged)} rows={rows} selected={selected} select={choose} />
        <div className="flex min-w-0 flex-col gap-3">
          <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
            <h3 className="font-bold">{a("Live queue")} · {queue.length}</h3>
            <label className="flex items-center gap-2 text-xs"><input type="checkbox" checked={flagged} onChange={e => {
              setFlagged(e.target.checked); choose("");
            }} />{a("Delays & incidents")}</label>
          </div>
          {selected && <button className="text-left text-xs font-bold text-brand underline" onClick={() => choose("")}>{a("Show all areas")}</button>}
          <div className="max-h-96 space-y-2 overflow-y-auto">
            {!queue.length && <p className="rounded-xl bg-background p-5 text-sm text-muted">{a("No activity matches these filters.")}</p>}
            {queue.map(item => <article key={item.id} className="space-y-2 rounded-xl border border-border p-3 text-xs">
              <div className="flex items-center gap-2 font-bold">
                <span style={{ color: tone(item) }}><AdminIcon name={layers[item.layer].icon} size={17} /></span>
                {a(layers[item.layer].name)} <span className="ml-auto font-mono font-normal text-muted">#{item.id.slice(0, 8)}</span>
              </div>
              <p>{a(item.status).replace(/([a-z])([A-Z])/g, "$1 $2")}
                {item.offered && <strong className="text-brand"> · {a("Offer sent")}</strong>}
                {item.issue && <strong className="text-red-600"> · {a("Incident")}</strong>}
                {item.delayed && <strong className="text-amber-700"> · {a("Delayed")}</strong>}
              </p>
              {item.arrivalAt && <p className="text-muted">{a(item.layer === "rides" && item.status === "Accepted" ? "Pickup ETA" : "Arrival estimate")} · {time(item.arrivalAt)}</p>}
              <div className="flex items-center justify-between gap-2">
                {area(item) ? <button type="button" onClick={() => choose(area(item))} className="font-semibold text-brand underline">{a(item.source)} ↗</button>
                  : <span className="text-muted">{a("No location shared")}</span>}
                <Link className="font-semibold hover:underline" href={item.layer === "alerts" ? "/admin?section=rides" :
                  "/admin?section=" + item.layer + "&search=" + item.id}>{a(item.layer === "alerts" ? "SOS alerts" : "Open record")} →</Link>
              </div>
            </article>)}
          </div>
          {data.limited.length > 0 && <p className="text-xs text-muted">{a("Showing up to 200 records per layer.")}</p>}
        </div>
      </div>
    </section>
    {data.layers.includes("orders") && <section className="admin-panel space-y-3 p-5">
      <h2 className="font-bold">{a("GrabFood road conditions")}</h2>
      <p className="text-sm text-muted">{report ? a("{traffic} traffic · {weather} until {time}", {
        traffic: a(report.traffic), weather: a(report.rain ? "Rain" : "Dry"), time: time(report.until),
      }) : a("No current report. Estimates use kitchen timing, past deliveries and available GPS.")}</p>
      {manage && <form key={report?.until ?? "none"} className="flex flex-wrap items-center gap-4 text-sm" onSubmit={async e => {
        e.preventDefault();
        const input = new FormData(e.currentTarget);
        await post(path + "/conditions", { traffic: input.get("traffic"), rain: input.has("rain") });
      }}>
        <label>{a("Traffic")} <select className="rounded-lg border border-border bg-background p-2" name="traffic" defaultValue={report?.traffic ?? "Normal"}>
          {["Normal", "Busy", "Heavy"].map(value => <option key={value} value={value}>{a(value)}</option>)}
        </select></label>
        <label className="flex items-center gap-2"><input type="checkbox" name="rain" defaultChecked={report?.rain} />{a("Rain")}</label>
        <button className="admin-button primary" disabled={busy}>{a("Apply citywide for 1 hour")}</button>
      </form>}
      {notice}
    </section>}
  </div>;
}
