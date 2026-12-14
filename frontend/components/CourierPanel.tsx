"use client";

import { useCallback, useState } from "react";
import type { ParcelDelivery } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import ParcelDetails, { useParcelFeed } from "./ParcelDetails";
import RideLocationSharing from "./RideLocationSharing";

function ProofField() {
  const { pick } = useT();
  return <label className="label block">
    {pick("Proof photo (optional)", "រូបថតបញ្ជាក់ (មិនចាំបាច់)")}
    <input className="input mt-1" name="file" type="file" accept="image/jpeg,image/png,image/webp" />
    <span className="text-xs font-normal text-muted">{pick("JPG, PNG or WebP up to 2 MB. Photograph the parcel without faces or address labels.", "JPG, PNG ឬ WebP ដល់ ២ MB។ ថតកញ្ចប់ដោយមិនបង្ហាញមុខ ឬស្លាកអាសយដ្ឋាន។")}</span>
  </label>;
}

function Handoff({ parcel, stop, busy, run }: {
  parcel: ParcelDelivery; stop: ParcelDelivery["stops"][number]; busy: boolean;
  run: (change: () => Promise<ParcelDelivery>) => void;
}) {
  const { api } = useAuth();
  const { pick } = useT();
  const [failed, setFailed] = useState(false);
  return <form onSubmit={e => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    const body = failed ? { status: "Failed" as const, failureReason: String(form.get("reason")).trim() }
      : { status: "Delivered" as const, deliveryPin: form.get("pin")?.toString() };
    const file = form.get("file");
    if (!failed && file instanceof File && file.size) {
      if (body.deliveryPin) form.set("deliveryPin", body.deliveryPin);
      form.delete("pin");
      run(() => api.post<ParcelDelivery>("deliveries/" + parcel.id + "/stops/" + stop.id + "/proof", form));
    } else run(() => api.completeStop(parcel.id, stop.id, body));
  }}>
    <fieldset disabled={busy} className="space-y-3 rounded-xl bg-background p-4">
      <h3 className="font-bold">{pick("Next drop-off", "កន្លែងប្រគល់បន្ទាប់")} · {stop.recipientName}</h3>
      <p className="break-words text-sm">{stop.address}</p>
      {failed ? <label className="label">{pick("Why couldn't you deliver?", "ហេតុអ្វីមិនអាចប្រគល់បាន?")}
        <input className="input mt-1" name="reason" required minLength={3} maxLength={300} />
      </label> : stop.codAmount > 0 && !stop.codCollected ?
        <button type="button" className="btn-primary" onClick={() => run(() => api.collectParcelCash(parcel.id, stop.id))}>
          {pick("Confirm cash collected", "បញ្ជាក់ការប្រមូលប្រាក់")} · {money(stop.codAmount)}
        </button> : stop.requiresPin && <label className="label">{pick("Recipient’s six-digit PIN", "លេខកូដ ៦ ខ្ទង់របស់អ្នកទទួល")}
          <input className="input mt-1" required name="pin" inputMode="numeric" pattern="[0-9]{6}" maxLength={6} autoComplete="off" />
        </label>}
      {!failed && (stop.codAmount === 0 || stop.codCollected) && <ProofField />}
      <div className="flex flex-wrap gap-2">
        {(failed || stop.codAmount === 0 || stop.codCollected) && <button className="btn-primary">{failed ? pick("Confirm failed delivery", "បញ្ជាក់ការដឹកមិនជោគជ័យ") : pick("Confirm delivery", "បញ្ជាក់ការប្រគល់")}</button>}
        <button type="button" className="btn-outline" onClick={() => setFailed(!failed)}>{failed ? pick("Back", "ត្រឡប់") : pick("Unable to deliver", "មិនអាចប្រគល់បាន")}</button>
      </div>
    </fieldset>
  </form>;
}

type FollowUp = {id:string;stopId:string;status:string;address:string;codAmount:number;codCollected:boolean;failureReason?:string};
function CourierFollowUp() {
  const {api}=useAuth();
  const {pick}=useT();
  const read=useCallback((signal:AbortSignal)=>api.read<FollowUp[]>("deliveries/courier/outstanding",signal),[api]);
  const {data,notice,busy,act}=useParcelFeed(read);
  return <>{notice}{data?.map(s=>{
    function move(action:string,confirm:string) {
      if(!window.confirm(confirm)) return;
      void act(async()=>{await api.post(`deliveries/${s.id}/stops/${s.stopId}/${action}`);return s.stopId;},
        old=>(old??[]).filter(row=>row.stopId!==s.stopId));
    }
    return <article key={s.stopId} className="card space-y-3 p-4">
      <p className="font-semibold">{s.address} · #{s.id.slice(0,8)}</p>
      <p>{s.failureReason} {s.codCollected && "COD · "+money(s.codAmount)}</p>
      {s.status==="Failed"?<div className="flex flex-wrap gap-2">
        <button className="btn-outline" disabled={busy} onClick={()=>move("retry",pick("Retry with a new recipient PIN?","សាកឡើងវិញដោយប្រើ PIN ថ្មី?"))}>{pick("Retry delivery","ព្យាយាមដឹកម្ដងទៀត")}</button>
        <button className="btn-primary" disabled={busy} onClick={()=>move("return",pick("Is the parcel back with the sender and any collected cash returned?","បានប្រគល់កញ្ចប់ និងប្រាក់ត្រឡប់ហើយឬនៅ?"))}>{pick("Confirm return","បញ្ជាក់ការត្រឡប់")}</button>
      </div>:<button className="btn-primary" disabled={busy} onClick={()=>move("cod/paid-out",pick("Has the sender received the collected cash?","អ្នកផ្ញើបានទទួលប្រាក់ហើយឬនៅ?"))}>{pick("Record cash payout","កត់ត្រាប្រាក់ប្រគល់ជូន")}</button>}
    </article>;
  })}</>;
}

export default function CourierPanel() {
  const { api } = useAuth();
  const { t, pick, dateLocale } = useT();
  const { data, notice, busy, act } = useParcelFeed(api.courierInbox);
  const active = data?.activeDelivery;
  const stop = active?.stops.find(s => s.status === "Pending");
  const [finished, setFinished] = useState<ParcelDelivery["status"] | null>(null);
  const run = (change: () => Promise<ParcelDelivery>) => void act(async () => {
    const parcel = await change();
    setFinished(["Delivered", "Failed"].includes(parcel.status) ? parcel.status : null);
    return parcel;
  }, (_, parcel) => ({ requests: [], activeDelivery: ["Delivered", "Failed"].includes(parcel.status) ? null : parcel }));

  return <section className="mt-6 space-y-4">
    <h2 className="text-xl font-bold">{pick("Parcel deliveries","ការដឹកកញ្ចប់")}</h2>
    <CourierFollowUp />
    {!active && finished && <p className="rounded-xl bg-brand-soft p-4 font-semibold" role="status">{t(`express.status.${finished}`)}</p>}
    {data && !active && !data.requests.length && <p className="card p-8 text-center text-muted">{pick("No open requests. New deliveries will appear here.", "មិនមានសំណើទេ។ ការដឹកថ្មីនឹងបង្ហាញនៅទីនេះ។")}</p>}
    {active ? <article key={active.id} className="card mx-auto max-w-3xl space-y-5 p-5">
      <ParcelDetails parcel={active} courier />
      <RideLocationSharing parcelId={active.id} />
      {active.status === "Accepted" && <form className="space-y-3" onSubmit={e => {
        e.preventDefault();
        const form = new FormData(e.currentTarget);
        const file = form.get("file");
        run(() => file instanceof File && file.size
          ? api.post<ParcelDelivery>("deliveries/" + active.id + "/pickup-proof", form)
          : api.moveParcel(active.id, "PickedUp"));
      }}>
        <ProofField />
        <button className="btn-primary w-full" disabled={busy}>{pick("Confirm pickup", "បញ្ជាក់ការទទួលកញ្ចប់")}</button>
      </form>}
      {active.status === "PickedUp" && <button className="btn-primary w-full" disabled={busy} onClick={() => run(() => api.moveParcel(active.id, "InTransit"))}>
        {pick("Start delivery", "ចាប់ផ្តើមដឹក")}
      </button>}
      {active.status === "InTransit" && stop && <Handoff key={stop.id} parcel={active} stop={stop} run={run} busy={busy} />}
    </article> : <div className="grid gap-4 md:grid-cols-2">
      {data?.requests.map(r => <article className="card space-y-3 p-5" key={r.id}>
        <header className="flex justify-between gap-3 font-bold">
          <span>{r.vehicleType} · {r.totalWeightKg} kg · {r.dropoffAddresses.length} {pick("drop-offs", "ទីតាំងប្រគល់")}</span>
          <span className="text-brand">{money(r.totalFare)}</span>
        </header>
        {r.scheduledPickupAt && <p>{new Date(r.scheduledPickupAt).toLocaleString(dateLocale)}</p>}
        <p className="break-words text-sm">{[r.pickupAddress, ...r.dropoffAddresses].join(" → ")}</p>
        <button className="btn-primary" disabled={busy} onClick={() => run(() => api.acceptParcel(r.id))}>{pick("Accept delivery", "ទទួលការដឹក")}</button>
      </article>)}
    </div>}
    {notice}
  </section>;
}
