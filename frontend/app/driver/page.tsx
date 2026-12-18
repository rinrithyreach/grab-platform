"use client";

import DemandMap from "@/components/DemandMap";
import NearbyMatching from "@/components/NearbyMatching";
import ScheduledPickup from "@/components/ScheduledPickup";
import { useNow } from "@/lib/clock";

import { useEffect, useState } from "react";
import { DeliveryPin, DropOffLink, FoodProgress } from "@/components/FoodProgress";
import Link from "next/link";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { formatPaid } from "@/lib/currency";
import { money } from "@/lib/brand";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import type { DriverJobs } from "@/lib/api";
import MerchantRideNavigation from "@/components/MerchantRideNavigation";
import RideLocationSharing from "@/components/RideLocationSharing";
import RideCancelButton from "@/components/RideCancelButton";
import RidePickupControls from "@/components/RidePickupControls";
import RideSos from "@/components/RideSos";

export default function DriverPage() {
  const { user, ready } = useAuth();
  const { t, pick } = useT();
  return <div className="mx-auto max-w-3xl space-y-5 px-4 py-8">
    <Link className="text-brand" href="/profile">← {t("profile.title")}</Link>
    <h1 className="text-3xl font-bold">{t("jobs.title")}</h1>
    {!ready ? t("common.loading") : user?.role === "Driver" ? <Jobs key={user.id} /> :
      <p>{pick("Sign in with a driver account.","សូមចូលដោយគណនីអ្នកបើកបរ។")} <Link href="/login" className="underline">{t("nav.login")}</Link></p>}
  </div>;
}

function Jobs() {
  const now = useNow();
  const { api } = useAuth();
  const { t, pick } = useT();
  const [pins, setPins] = useState<Record<string, string>>({});
  const [offset, setOffset] = useState(0);
  const [data,setData] = useState<DriverJobs>();
  const [error,setError] = useState("");
  const [loadError,setLoadError] = useState("");
  const [busy,setBusy] = useState(false);
  const [revision,refresh] = useState(0);
  useEffect(() => refreshWhileVisible(async signal => {
    try {
      const result = await api.driverJobs(signal);
      if (!signal.aborted) {
        setData(result);
        setOffset(result.serverTime ? Date.parse(result.serverTime) - Date.now() : 0);
        setLoadError("");
      }
    }
    catch (e) { if (!signal.aborted) setLoadError(errorMessage(e,t)); }
  },4000), [api,t,revision]);
  function distance(id: string) {
    const km = data?.pickupKm?.[id];
    return km == null ? null : <p className="text-sm font-semibold" role="status">
      {km.toFixed(2)} {pick("km to pickup", "គីឡូម៉ែត្រទៅកន្លែងទទួល")}
      {data?.pickupMinutes?.[id] && <span className="text-muted"> · ≈ {data.pickupMinutes[id]} {pick("min", "នាទី")}</span>}
    </p>;
  }
  const offer = data?.offer;
  const ride = data?.rides.find(r => r.id === offer?.jobId && r.status === "Pending");
  const meal = data?.food.find(o => o.id === offer?.jobId && !o.assigned);
  async function act(change: () => Promise<unknown>) {
    if (busy) return;
    setBusy(true); setError("");
    try { await change(); }
    catch (e) { setError(errorMessage(e,t)); }
    finally { refresh(v=>v+1); setBusy(false); }
  }
  return <>
    {loadError && <p role="alert">{loadError}</p>}
    {error && <p role="alert" className="text-red-600">{error}</p>}
    {!data ? !loadError && t("common.loading") : <>
      {data.isAvailable && offer && (ride || meal) && <TimedOffer key={offer.id} expires={Date.parse(offer.expiresAt) - offset}
        busy={busy} pass={() => act(() => api.post("driver-jobs/offers/" + offer.id + "/pass"))}
        accept={() => act(() => ride ? api.updateRideStatus(ride.id, "Accepted") : api.foodJob(offer.jobId, "claim"))}>
        {ride && <>
          <p className="text-lg font-bold">GrabRide · {money(ride.fare)}</p>
          <p>{[ride.pickupLocation, ride.waypoints, ride.destination].filter(Boolean).join(" → ")}</p>
          <ScheduledPickup ride={ride} />
          {ride.shared && <p>{pick("Two passengers · split cash", "អ្នកដំណើរពីរនាក់ · ចែកថ្លៃ")}</p>}
        </>}
        {meal && <>
          <p className="text-lg font-bold">GrabFood · {money(meal.deliveryFee)}</p>
          <p>{meal.merchant} · {meal.pickup}</p>
          <FoodProgress order={meal} />
        </>}
        {distance(offer.jobId)}
      </TimedOffer>}
      <section className="rounded-2xl bg-brand-soft p-6">
        <p className="text-sm font-semibold">{pick("Gross earnings · completed jobs","ចំណូលសរុប · ការងារបញ្ចប់")}</p>
        <p className="text-3xl font-bold text-brand">{money(data.rideTotal+data.foodTotal)}</p>
        <p className="mt-2 text-sm">GrabRide {money(data.rideTotal)} · GrabFood {money(data.foodTotal)}</p>
      </section>
      {data.isAvailable && <>
        <NearbyMatching />
        <DemandMap />
        {data.batches?.map(pair => {
          const first = data.food.find(o => o.id === pair.firstId);
          const second = data.food.find(o => o.id === pair.secondId);
          if (!first || !second) return null;
          return <section key={pair.firstId} className="space-y-3 rounded-2xl border border-brand bg-brand-soft p-5">
            <p className="text-sm font-bold text-brand">{pick("Two ready orders · one pickup", "ពីរការបញ្ជាទិញ · ទទួលតែម្តង")}</p>
            <h3 className="text-lg font-bold">{first.merchant} · {money(pair.earnings)}</h3>
            <p className="text-sm">{first.pickup} · #{first.id.slice(0, 8)} → #{second.id.slice(0, 8)}</p>
            <p className="text-sm">{pick(`Saves about ${pair.savedKm} km compared with separate trips. Extra distance to the second customer is ${pair.extraKm} km.`,
              `ចំណេញប្រហែល ${pair.savedKm} គីឡូម៉ែត្រ។ ផ្លូវបន្ថែមទៅអតិថិជនទីពីរ ${pair.extraKm} គីឡូម៉ែត្រ។`)}</p>
            <button type="button" className="btn-primary" disabled={busy}
              onClick={() => act(() => api.post("driver-jobs/batch", { firstId: pair.firstId, secondId: pair.secondId }))}>
              {pick("Accept both deliveries", "ទទួលការដឹកទាំងពីរ")}
            </button>
          </section>;
        })}
      </>}
      {data.food.length > 1 && !data.isAvailable && <p className="rounded-xl bg-brand-soft p-4 text-sm font-semibold">
        {pick("Confirm both pickups before leaving. Follow the suggested stop order and check each delivery PIN separately.",
          "បញ្ជាក់ការទទួលទាំងពីរមុនចាកចេញ។ ដឹកតាមលំដាប់ និងពិនិត្យលេខកូដនីមួយៗ។")}
      </p>}
      <h2 className="text-lg font-bold">{data.vehicleType} · {data.isAvailable ? pick("Available jobs","ការងារដែលអាចទទួលបាន") : pick("Current assignment","ការងារបច្ចុប្បន្ន")}</h2>
      {!data.food.length && !data.rides.length && <p className="card p-5">{pick("No jobs right now. This list refreshes automatically.","មិនមានការងារឥឡូវនេះ។ បញ្ជីនេះធ្វើបច្ចុប្បន្នភាពស្វ័យប្រវត្តិ។")}</p>}
      {data.rides.map(r => <article key={r.id} className="card space-y-3 p-5">
        <p className="font-bold text-brand">GrabRide · {r.vehicleType} · {money(r.fare)}</p>
        {distance(r.id)}
        <ScheduledPickup ride={r} />
        <p>{r.pickupLocation} → {r.waypoints && r.waypoints+" → "}{r.destination}</p>
        {r.shared && <p>Two passengers · split cash</p>}
        {r.status==="Accepted" && r.needsPin && <DeliveryPin value={pins[r.id] ?? ""} onChange={pin=>setPins({...pins,[r.id]:pin})} />}
        {data.rider?.rideId === r.id && <p>{data.rider.name} {data.rider.phone && <a className="text-brand underline" href={`tel:${data.rider.phone}`}>{data.rider.phone}</a>}</p>}
        {r.status !== "Pending" && <MerchantRideNavigation ride={r} />}
        <RidePickupControls ride={r} onChange={() => refresh(v => v + 1)} />
        <div className="flex flex-wrap gap-2">
          {r.status==="InProgress" && r.nextStop ?
          <button className="btn-primary" disabled={busy} onClick={()=>act(()=>api.post("rides/"+r.id+"/arrive",r.nextStop))}>Confirm stop · {r.nextStop.name}</button> :
          <button className="btn-primary" disabled={busy || (r.status === "Accepted" && !!r.scheduledFor && Date.parse(r.scheduledFor) > now)} onClick={() => act(() => api.updateRideStatus(r.id,r.status === "Pending" ? "Accepted" : r.status === "Accepted" ? "InProgress" : "Completed",pins[r.id]))}>
            {r.status === "Pending" ? pick("Accept ride","ទទួលការធ្វើដំណើរ") : r.status === "Accepted" ? pick("Start ride","ចាប់ផ្ដើមដំណើរ") : pick("Complete ride","បញ្ចប់ដំណើរ")}</button>}
          {r.status === "Accepted" && <RideCancelButton ride={r} role="Driver" className="btn-outline" onCancelled={() => refresh(v => v + 1)} />}
          {r.status !== "Pending" && <RideSos ride={r} passenger={false} />}
        </div>
      </article>)}
      {data.food.map((o, index) => <article key={o.id} className="card space-y-3 p-5">
        <p className="font-bold text-brand">GrabFood · {o.merchant} · {money(o.deliveryFee)}</p>
        <p className="text-xs font-semibold text-muted">{o.assigned && data.food.length > 1 && pick(`Stop ${index + 1} · `, `ទីតាំង ${index + 1} · `)}#{o.id.slice(0, 8)}</p>
        {distance(o.id)}
        <p>{o.pickup}{o.assigned && <> → {o.address} {o.phone && <a className="text-brand underline" href={`tel:${o.phone}`}>{o.phone}</a>}</>}</p>
        <FoodProgress order={{ ...o, arrival: data.arrivals?.[o.id] }} />
        <DropOffLink lat={o.latitude} lng={o.longitude} />
        {o.assigned && <p className="font-semibold">{o.cashDue > 0
          ? pick("Collect cash", "ប្រមូលសាច់ប្រាក់") + " · " + formatPaid(o.cashDue, o.currency, o.exchangeRate)
          : pick("No cash due", "មិនចាំបាច់ប្រមូលសាច់ប្រាក់")}</p>}
        {o.issue && <p role="status">{pick("Awaiting return confirmation","រង់ចាំការបញ្ជាក់")} · {o.issue}</p>}
        {o.assigned && !o.issue && <button type="button" className="btn-outline" disabled={busy} onClick={()=>{
          const reason=window.prompt(pick("Why can't you deliver this order?", "ហេតុអ្វីមិនអាចដឹកបាន?"));
          if (reason) void act(()=>api.post("driver-jobs/"+o.id+"/issue",{reason}));
        }}>{o.status==="Accepted" ? pick("Release job","បោះបង់ការងារ") : pick("Report failed delivery","រាយការណ៍ការដឹកបរាជ័យ")}</button>}
        {o.assigned && !o.issue && o.status === "OnTheWay" && <RideLocationSharing orderId={o.id} />}
        {o.assigned && !o.issue && o.status === "OnTheWay" && o.requiresPin &&
          <DeliveryPin value={pins[o.id] ?? ""} onChange={pin => setPins({ ...pins, [o.id]: pin })} />}
        <button className="btn-primary" disabled={busy || !!o.issue ||
          (o.assigned && o.status === "Accepted" && !!o.estimatedReadyAt && !o.readyAt) ||
          (o.status === "OnTheWay" && o.requiresPin && pins[o.id]?.length !== 6)}
          onClick={() => act(async () => {
            await api.foodJob(o.id, !o.assigned ? "claim" : o.status === "Accepted" ? "pickup" : "deliver", pins[o.id]);
            setPins(current => ({ ...current, [o.id]: "" }));
          })}>
          {!o.assigned ? pick("Accept delivery","ទទួលការដឹក") : o.status === "Accepted" ? pick("Confirm pickup","បញ្ជាក់ការទទួល") : pick("Mark delivered","បានដឹកជូន")}</button>
      </article>)}
    </>}
    <div className="flex flex-wrap gap-3">
      <Link className="btn-outline" href="/messages">{pick("Messages","សារ")}</Link>
      <Link className="btn-outline" href="/earnings">{pick("Earnings & payouts","ចំណូល និងការទូទាត់")}</Link>
    </div>
    <Link href="/support" className="btn-outline">{t("help.title")}</Link>
  </>;
}

function TimedOffer({ expires, busy, accept, pass, children }: {
  expires: number; busy: boolean; accept: () => void; pass: () => void; children: React.ReactNode;
}) {
  const { pick } = useT();
  const [now, tick] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => tick(Date.now()), 500);
    return () => clearInterval(timer);
  }, []);
  const seconds = Math.ceil((expires - now) / 1000);
  if (seconds <= 0) return null;
  return <section className="space-y-3 rounded-2xl border-2 border-brand bg-background p-5 shadow-sm">
    <div className="flex items-center justify-between gap-2">
      <h2 role="status" className="font-bold text-brand">{pick("New driver offer", "ការងារថ្មីសម្រាប់អ្នក")}</h2>
      <span role="timer" className="rounded-full bg-brand-soft px-3 py-1 font-bold tabular-nums text-brand">{seconds} {pick("sec", "វិនាទី")}</span>
    </div>
    {children}
    <p className="text-sm text-muted">{pick("Other drivers can still accept. Pass to offer this job to the next driver.", "អ្នកបើកបរផ្សេងអាចទទួលបាន។ រំលងដើម្បីផ្តល់ការងារទៅអ្នកបើកបរបន្ទាប់។")}</p>
    <div className="flex gap-2">
      <button className="btn-primary flex-1" disabled={busy} onClick={accept}>{pick("Accept offer", "ទទួលការងារ")}</button>
      <button className="btn-outline" disabled={busy} onClick={pass}>{pick("Pass", "រំលង")}</button>
    </div>
  </section>;
}
