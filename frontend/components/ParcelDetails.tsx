"use client";

import { useEffect, useRef, useState } from "react";
import type { ParcelDelivery } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import RideMap from "./RideMap";
import {LabelTools} from "./LabelTools";

function ProofPhoto({ deliveryId, photoId }: { deliveryId: string; photoId: string }) {
  const { api } = useAuth();
  const { t, pick } = useT();
  const [url, setUrl] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function toggle() {
    if (url) { setUrl(""); return; }
    setBusy(true); setError("");
    try {
      const photo = await api.read<{ url: string }>("deliveries/" + deliveryId + "/proof/" + photoId);
      setUrl(photo.url);
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }
  return <div className="mt-2">
    <button type="button" className="font-medium text-brand underline" disabled={busy} aria-expanded={!!url} onClick={toggle}>
      {url ? pick("Hide photo", "លាក់រូបថត") : pick("View proof photo", "មើលរូបថតបញ្ជាក់")}
    </button>
    {error && <p role="alert" className="text-red-600">{error}</p>}
    {/* The authenticated API returns an inline image, never a public file URL. */}
    {/* eslint-disable-next-line @next/next/no-img-element */}
    {url && <img className="mt-2 max-h-72 max-w-full rounded-xl object-contain" src={url} alt={pick("Parcel handoff", "ការប្រគល់កញ្ចប់")} />}
  </div>;
}

// Ignore polls started before a mutation. Keep the most recent successful view during a retry.
export function useParcelFeed<T>(read: (signal: AbortSignal) => Promise<T>) {
  const { t } = useT();
  const [data, setData] = useState<T | null>(null);
  const [loadError, setLoadError] = useState("");
  const [actionError, setActionError] = useState("");
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const changing = useRef(false);
  const version = useRef(0);
  useEffect(() => refreshWhileVisible(async signal => {
    if (changing.current) return;
    const current = version.current;
    try {
      const value = await read(signal);
      if (!signal.aborted && current === version.current) { setData(value); setLoadError(""); }
    } catch (err) { if (!signal.aborted && current === version.current) setLoadError(errorMessage(err, t)); }
  }, 3500), [read, revision, t]);

  async function act<R>(change: () => Promise<R>, update: (previous: T, next: R) => T) {
    if (changing.current) return;
    changing.current = true;
    version.current++;
    setBusy(true); setActionError("");
    try {
      const result = await change();
      setData(previous => previous && update(previous, result));
    } catch (err) { setActionError(errorMessage(err, t)); }
    finally { changing.current = false; setBusy(false); setRevision(n => n + 1); }
  }
  const notice = <div aria-live="polite">
    {!data && !loadError && <p>{t("common.loading")}</p>}
    {loadError && <p role="alert">{loadError} <button className="btn-outline" onClick={() => setRevision(n => n + 1)}>{t("merchant.retry")}</button></p>}
    {actionError && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{actionError}</p>}
  </div>;
  return { data, busy, act, notice };
}

export default function ParcelDetails({ parcel, courier = false }: { parcel: ParcelDelivery; courier?: boolean }) {
  const { t, pick, dateLocale } = useT();
  const [tracking, setTracking] = useState(courier);
  const pending = parcel.stops.find(s => s.status === "Pending");
  const active = ["Accepted", "PickedUp", "InTransit"].includes(parcel.status);
  const from = { name: parcel.pickupAddress, km: parcel.pickupAddress, lat: parcel.pickupLatitude, lng: parcel.pickupLongitude };
  return <div className="space-y-4 break-words">
    <header className="flex flex-wrap justify-between gap-2">
      <div>
        <p className="font-bold text-brand" role="status">{t(`express.status.${parcel.status}`)}</p>
        <p className="mt-1 text-xs text-muted">#{parcel.id.slice(0, 8).toUpperCase()} · {new Date(parcel.createdAt).toLocaleString(dateLocale)}</p>
      </div>
      <strong className="text-xl">{money(parcel.totalFare)}</strong>
      <p className="w-full text-sm text-muted">{parcel.vehicleType} · {parcel.serviceType} · {parcel.insuranceTier}</p>
    </header>
    {parcel.scheduledPickupAt && <p className="text-sm font-semibold">{pick("Pickup", "ពេលយកកញ្ចប់")} · {new Date(parcel.scheduledPickupAt).toLocaleString(dateLocale)}</p>}
    <div className="border-l-2 border-brand pl-4 text-sm">
      <p className="font-bold">{t("express.sender")} · {parcel.pickupName}</p>
      <p>{parcel.pickupAddress}</p>
      {parcel.pickupProofPhotoId && <ProofPhoto deliveryId={parcel.id} photoId={parcel.pickupProofPhotoId} />}
      <a className="text-brand underline" href={`tel:${parcel.pickupPhone}`}>{parcel.pickupPhone}</a>
    </div>
    {parcel.stops.map((s, i) => <div key={s.id} className="border-l-2 border-border pl-4 text-sm">
      <p className="font-bold">{t("express.recipient")} {i + 1} · {s.recipientName}</p>
      <p>{s.address}</p>
      <LabelTools stop={s} courier={courier} status={parcel.status} />
      {s.proofPhotoId && <ProofPhoto deliveryId={parcel.id} photoId={s.proofPhotoId} />}
      <a className="text-brand underline" href={`tel:${s.recipientPhone}`}>{s.recipientPhone}</a>
      <p className="mt-1 text-muted">{s.description} · {s.weightKg} kg</p>
      {s.codAmount>0 && <p className="font-semibold">COD · {money(s.codAmount)} · {s.codReturned ? pick("Cash returned","បានប្រគល់ប្រាក់ត្រឡប់") : s.codPaidOut ? pick("Paid to sender","បានបង់ជូនអ្នកផ្ញើ") : s.codCollected ? pick("Collected","បានប្រមូល") : pick("Uncollected","មិនទាន់ប្រមូល")}</p>}
      {s.status !== "Pending" && <p className="font-semibold">{t(`express.status.${s.status}`)} {s.failureReason}</p>}
      {!courier && s.deliveryPin && <div className="mt-2 rounded-xl bg-brand-soft p-3">
        <p className="font-bold text-brand">PIN · <span className="tracking-widest">{s.deliveryPin}</span></p>
        <p className="mt-1 text-xs">{pick("Share with this recipient. Give the PIN to the courier only when the parcel arrives.", "ផ្ញើលេខកូដឱ្យអ្នកទទួលនេះ។ ប្រគល់លេខកូដឱ្យអ្នកដឹកតែនៅពេលកញ្ចប់មកដល់។")}</p>
      </div>}
    </div>)}
    {active && !courier && <p className="text-sm font-semibold">{pick("Courier", "អ្នកដឹក")} · {parcel.courierName} <a className="text-brand underline" href={`tel:${parcel.courierPhone}`}>{parcel.courierPhone}</a></p>}
    {active && pending && <>
      <button className="btn-outline text-sm" aria-expanded={tracking} onClick={() => setTracking(!tracking)}>{t(tracking ? "orders.hideMap" : "express.track")}</button>
      {tracking && <RideMap from={from} to={{ name: pending.address, km: pending.address, lat: pending.latitude, lng: pending.longitude }}
        driver={parcel.courierLocation ?? undefined} trackingPhase={parcel.status === "Accepted" ? "pickup" : "trip"} label={t("express.mapLabel")} />}
    </>}
  </div>;
}
