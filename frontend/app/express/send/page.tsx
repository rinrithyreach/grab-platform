"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import BackButton from "@/components/BackButton";
import LoginRequired from "@/components/LoginRequired";
import RideMap from "@/components/RideMap";
import type { ParcelQuote, ParcelRequest, ParcelStop, User } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useNow } from "@/lib/clock";
import { useT } from "@/lib/i18n";
import { normalizePhoneNumber } from "@/lib/phone";
import { usePlatformSettings } from "@/lib/platform";
import { PLACES, optimalStops, type Place } from "@/lib/places";
import { toast } from "@/lib/toast";

const limits = { Documents: 0.5, Small: 3, Medium: 10, Large: 50 };
type Size = keyof typeof limits;

function Contact({ index, user, point, onPoint }: {
  index: number; user: User; point: Place; onPoint: (place: Place) => void;
}) {
  const { t, pick } = useT();
  const [size, setSize] = useState<Size>("Small");
  const sender = index === 0;
  const selected = PLACES.indexOf(point);
  return <section className="card space-y-4 p-5">
    <h2 className="text-lg font-bold">{sender ? t("express.sender") : `${t("express.recipient")} ${index}`}</h2>
    <div className="grid gap-4 sm:grid-cols-2">
      <label className="label">{t("express.name")}
        <input required className="input mt-1" name={`name${index}`} minLength={2} maxLength={120} defaultValue={sender ? user.fullName : ""} />
      </label>
      <label className="label">{t("express.phone")}
        <input required className="input mt-1" type="tel" name={`phone${index}`} maxLength={30} defaultValue={sender ? user.phoneNumber : ""} />
      </label>
    </div>
    <label className="label">{t(sender ? "express.pickupArea" : "express.dropoffArea")}
      <select className="input mt-1" value={selected} onChange={e => onPoint(PLACES[Number(e.target.value)])}>
        {selected === -1 && <option value={-1}>{point.lat.toFixed(5)}, {point.lng.toFixed(5)}</option>}
        {PLACES.map((place, i) => <option key={place.name} value={i}>{pick(place.name, place.km)}</option>)}
      </select>
    </label>
    <label className="label">{t(sender ? "express.pickupAddress" : "express.dropoffAddress")}
      <input className="input mt-1" required name={`address${index}`} minLength={5} maxLength={300} placeholder={pick("House number, street and district", "លេខផ្ទះ ផ្លូវ និងខណ្ឌ")} />
    </label>
    {!sender && <>
      <label className="label">{pick("Cash to collect · USD (optional, up to $200)", "ប្រាក់ត្រូវប្រមូល · ដុល្លារ (រហូតដល់ $200)")}
        <input className="input mt-1" type="number" name={`cod${index}`} min="0" max="200" step="0.01" placeholder="0.00" />
      </label>
      <label className="label">{t("express.description")}
        <input className="input mt-1" name={`description${index}`} minLength={3} maxLength={300} required />
      </label>
      <div className="grid grid-cols-2 gap-3">
        <label className="label">{pick("Parcel size", "ទំហំកញ្ចប់")}
          <select className="input mt-1" name={`size${index}`} value={size} onChange={e => setSize(e.target.value as Size)}>
            <option value="Documents">{t("express.size.document")}</option>
            <option value="Small">{t("express.size.small")}</option>
            <option value="Medium">{t("express.size.medium")}</option>
            <option value="Large">{pick("Large · rickshaw or car","ធំ · កង់បី ឬរថយន្ត")}</option>
          </select>
        </label>
        <label className="label">{t("express.weight")}
          <input className="input mt-1" required name={`weight${index}`} type="number" inputMode="decimal" step="0.01" min="0.01" max={limits[size]} />
          <span className="mt-1 block text-xs font-normal text-muted">{t("express.maxWeight", { n: limits[size] })}</span>
        </label>
      </div>
    </>}
  </section>;
}

function Booking({ user }: { user: User }) {
  const { api } = useAuth();
  const { t, pick } = useT();
  const router = useRouter();
  const now = useNow();
  const [points, setPoints] = useState<Place[]>([PLACES[0], PLACES[2]]);
  // Keep each recipient's uncontrolled form fields and size selection with their map pin.
  const [keys, setKeys] = useState([0, 1]);
  const [undo, setUndo] = useState<number[] | null>(null);
  const route = points.length > 2 ? optimalStops(points) : null;
  const [pin, setPin] = useState(1);
  const [service,setService] = useState<ParcelRequest["serviceType"]>("Instant");
  const [vehicle,setVehicle] = useState<NonNullable<ParcelRequest["vehicleType"]>>("Motorcycle");
  const scheduled = service === "Scheduled";
  const maxWeight = {Motorcycle:10,Rickshaw:30,Car:50}[vehicle];
  const [review, setReview] = useState<{ body: ParcelRequest; quote: ParcelQuote } | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const expired = review && now >= Date.parse(review.quote.expiresAt);
  const locked = busy || !!review;
  function changePoint(index: number, point: Place) {
    setUndo(null);
    setPoints(previous => previous.map((old, i) => i === index ? point : old));
    setPin(index);
  }

  function reorder(order: number[], remember: boolean) {
    setUndo(remember ? keys.map((_, i) => order.indexOf(i)) : null);
    setKeys(order.map(i => keys[i]));
    setPoints(order.map(i => points[i]));
    setPin(order.indexOf(pin));
    setError("");
  }

  async function submit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setError("");
    if (review && Date.now() < Date.parse(review.quote.expiresAt)) {
      setBusy(true);
      try {
        await api.bookParcel(review.body);
        toast(t("express.booked"));
        router.replace("/deliveries");
      } catch (err) { setError(errorMessage(err, t)); setBusy(false); }
      return;
    }
    const form = new FormData(event.currentTarget);
    const field = (key: string) => String(form.get(key) ?? "").trim();
    const body: ParcelRequest = review?.body ?? {
      pickupName: field("name0"), pickupPhone: field("phone0"), pickupAddress: field("address0"),
      pickupLatitude: points[0].lat, pickupLongitude: points[0].lng,
      serviceType: service, vehicleType: vehicle, insuranceTier: field("insurance") as ParcelRequest["insuranceTier"],
      scheduledPickupAt: scheduled ? field("scheduled") + ":00+07:00" : null,
      prohibitedItemsAcknowledged: form.has("acknowledge"), requireDeliveryPin: true,
      stops: points.slice(1).map(({ lat, lng }, i): ParcelStop => ({
        latitude: lat, longitude: lng, address: field(`address${i + 1}`),
        recipientName: field(`name${i + 1}`), recipientPhone: field(`phone${i + 1}`),
        description: field(`description${i + 1}`), parcelSize: field(`size${i + 1}`) as Size,
        weightKg: Number(field(`weight${i + 1}`)), codAmount: Number(field(`cod${i + 1}`)),
      })),
    };
    if (!normalizePhoneNumber(body.pickupPhone) || body.pickupName.length < 2 ||
      body.stops.some(stop => stop.recipientName.length < 2 || !normalizePhoneNumber(stop.recipientPhone))) {
      setError(t("express.error.contact")); return;
    }
    if (points.some((p, i) => i && p.lat === points[i - 1].lat && p.lng === points[i - 1].lng)) {
      setError(t("express.error.route")); return;
    }
    if (body.stops.reduce((total, s) => total + s.weightKg, 0) > maxWeight) {
      setError(pick("Total weight limit","កម្រិតទម្ងន់សរុប")+" · "+maxWeight+" kg"); return;
    }
    setBusy(true);
    try { setReview({ body, quote: await api.quoteParcel(body) }); }
    catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }

  return <form onSubmit={submit} className="mt-6 grid items-start gap-6 lg:grid-cols-[1.15fr_1fr]">
    <fieldset disabled={locked} className="min-w-0 space-y-4">
      {points.map((point, i) => <Contact key={keys[i]} user={user} index={i} point={point} onPoint={p => changePoint(i, p)} />)}
      <div className="flex flex-wrap gap-3">
        {points.length < 6 && <button type="button" className="btn-outline text-sm" onClick={() => {
          setKeys([...keys, Math.max(...keys) + 1]); setUndo(null);
          setPoints([...points, PLACES.find(p => !points.includes(p))!]); setPin(points.length);
        }}>{pick("+ Add a drop-off", "+ បន្ថែមទីតាំងប្រគល់")}</button>}
        {points.length > 2 && <button type="button" className="btn-outline text-sm" onClick={() => {
          setKeys(keys.slice(0, -1)); setUndo(null);
          setPoints(points.slice(0, -1)); setPin(Math.min(pin, points.length - 2));
        }}>{pick("Remove last drop-off", "លុបទីតាំងចុងក្រោយ")}</button>}
      </div>
      <div className="card space-y-4 p-5">
        <label className="label">{pick("Delivery speed","ល្បឿនដឹកជញ្ជូន")}
          <select className="input mt-1" value={service} onChange={e=>{ setService(e.target.value as ParcelRequest["serviceType"]); if(e.target.value==="SameDay") setVehicle("Motorcycle"); }}>
            <option value="Instant">{pick("Instant","ភ្លាមៗ")}</option>
            <option value="SameDay">{pick("Same day · Motorcycle","ក្នុងថ្ងៃ · ម៉ូតូ")}</option>
            <option value="Scheduled">{pick("Schedule pickup","កំណត់ពេលយកកញ្ចប់")}</option>
          </select>
        </label>
        <div className="grid grid-cols-2 gap-3">
          <label className="label">{pick("Vehicle","យានយន្ត")}
            <select className="input mt-1" disabled={service==="SameDay"} value={vehicle} onChange={e=>setVehicle(e.target.value as typeof vehicle)}>
              <option value="Motorcycle">{pick("Motorcycle","ម៉ូតូ")}</option><option value="Rickshaw">{pick("Rickshaw","កង់បី")}</option><option value="Car">{pick("Car","រថយន្ត")}</option>
            </select>
          </label>
          <label className="label">{pick("Insurance · demo","ធានារ៉ាប់រង · សាកល្បង")}
            <select className="input mt-1" name="insurance"><option value="Basic">Basic</option><option value="Standard">Standard +$0.20</option><option value="Premium">Premium +$0.35</option></select>
          </label>
        </div>
        {scheduled && <label className="label">{pick("Phnom Penh time · 30 minutes to 7 days ahead", "ម៉ោងភ្នំពេញ · ពី ៣០ នាទី ដល់ ៧ ថ្ងៃខាងមុខ")}
          <input className="input mt-2" type="datetime-local" required name="scheduled" />
        </label>}
        <label className="flex items-start gap-3 text-sm"><input type="checkbox" name="acknowledge" required className="mt-1" />
          {pick("I confirm that my parcels contain no prohibited items.", "ខ្ញុំបញ្ជាក់ថាកញ្ចប់របស់ខ្ញុំមិនមានវត្ថុហាមឃាត់ទេ។")}
        </label>
      </div>
    </fieldset>
    <aside className="card min-w-0 space-y-4 p-5 lg:sticky lg:top-24">
      <h2 className="text-lg font-bold">{t("express.estimate")}</h2>
      {!review && route && <section className="space-y-2 rounded-xl bg-brand-soft p-4 text-sm" aria-live="polite">
        <h3 className="font-bold">{pick("Best drop-off order", "លំដាប់ប្រគល់ល្អបំផុត")}</h3>
        {!Number.isFinite(route.best) ? <p>{pick("Choose different pins for consecutive stops.", "សូមជ្រើសទីតាំងខុសគ្នាសម្រាប់ចំណុចបន្តបន្ទាប់។")}</p> :
          <>
            <p>{t("express.sender")} → {route.order.slice(1).map(i => t("express.recipient") + " " + i).join(" → ")}</p>
            <p className="tabular-nums">{route.changed && <>{route.before.toFixed(2)} → </>}{route.best.toFixed(2)} km · {pick("Straight-line distance", "ចម្ងាយត្រង់")}</p>
            {route.changed ? <button type="button" disabled={busy} className="btn-primary text-sm" onClick={() => reorder(route.order, true)}>
              {pick("Apply route", "ប្រើផ្លូវនេះ")}</button> : <p className="font-semibold text-brand">{pick("Shortest sequence selected", "បានជ្រើសលំដាប់ខ្លីបំផុត")}</p>}
            {undo && <button type="button" className="underline" disabled={busy} onClick={() => reorder(undo, false)}>
              {pick("Restore original order", "ត្រឡប់ទៅលំដាប់ដើម")}</button>}
          </>}
      </section>}
      <div className="flex flex-wrap gap-2">
        {points.map((_, i) => <button type="button" key={i} className={`${pin === i ? "btn-primary" : "btn-outline"} h-9 text-xs`}
          aria-pressed={pin === i} onClick={() => setPin(i)}>{i ? `${t("express.recipient")} ${i}` : t("express.sender")}</button>)}
      </div>
      {!locked && <p className="text-sm text-muted">{pick("Choose a person above, then tap the map to adjust their pin.", "ជ្រើសរើសអ្នកផ្ញើ ឬអ្នកទទួល រួចចុចផែនទីដើម្បីកែទីតាំង។")}</p>}
      <RideMap key={pin} from={points[pin ? pin - 1 : 1]} to={points[pin]} label={t("express.mapLabel")}
        onDestinationChange={locked ? undefined : p => changePoint(pin, { ...p, name: "Map pin", km: "ទីតាំងលើផែនទី" })} />
      <p className="text-xs text-muted">{vehicle} · {maxWeight} kg · {pick("Straight-line estimate","តម្លៃតាមចម្ងាយត្រង់")}</p>
      {review && <div className="space-y-2 rounded-2xl bg-brand-soft p-4" role="status">
        <strong className="text-2xl text-brand">{money(review.quote.totalFare)}</strong>
        <p className="text-sm">{review.body.vehicleType} · {review.body.insuranceTier} · {money(review.quote.insuranceFare ?? 0)}</p>
        {!!review.quote.codAmount && <p className="text-sm">{pick("Cash to collect","ប្រាក់ត្រូវប្រមូល")} · {money(review.quote.codAmount)} · {pick("Fee","ថ្លៃសេវា")} {money(review.quote.codFee ?? 0)}</p>}
        <p className="text-sm">{review.quote.distanceKm.toFixed(2)} km · {review.quote.etaMinutes} {pick("minutes", "នាទី")}</p>
        <p className="break-words text-sm">{[review.body.pickupAddress, ...review.body.stops.map(s => s.address)].join(" → ")}</p>
        {expired && <p>{pick("Estimate expired. Check the fare again.", "តម្លៃបានផុតកំណត់។ សូមពិនិត្យម្ដងទៀត។")}</p>}
      </div>}
      <p className="text-sm text-muted">{t("express.cash")}</p>
      {error && <p className="text-sm text-red-600 dark:text-red-400" role="alert">{error}</p>}
      <button className="btn-primary w-full" disabled={busy}>{busy ? pick("Please wait…", "សូមរង់ចាំ…") :
        review && !expired ? t("express.submit") : pick("Check fare", "ពិនិត្យតម្លៃ")}</button>
      {review && <button type="button" className="btn-outline w-full" disabled={busy} onClick={() => { setReview(null); setError(""); }}>{pick("Edit details", "កែព័ត៌មាន")}</button>}
    </aside>
  </form>;
}

export default function SendParcelPage() {
  const { ready, user } = useAuth();
  const settings = usePlatformSettings();
  const { t, pick } = useT();
  return <div className="mx-auto max-w-6xl px-4 py-8">
    <BackButton href="/express" />
    <h1 className="mt-2 text-3xl font-bold">{t("express.sendParcel")}</h1>
    {!ready ? <p className="mt-4" role="status">{t("common.loading")}</p> :
      settings?.expressEnabled === false ? <p className="mt-4">{pick("Parcel booking is temporarily paused.", "ការផ្ញើកញ្ចប់ត្រូវបានផ្អាកជាបណ្តោះអាសន្ន។")}</p> :
      !user ? <LoginRequired what="express.sendParcel" returnTo="/express/send" /> :
      user.role !== "Customer" ? <p className="mt-4">{pick("Sign in with a customer account to send a parcel.", "ចូលគណនីអតិថិជនដើម្បីផ្ញើកញ្ចប់។")}</p> :
        <Booking key={user.id} user={user} />}
  </div>;
}
