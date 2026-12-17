"use client";

import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import type { FeedbackSummary, MerchantOrder, RideDriverLocation } from "@/lib/api";
import { useT } from "@/lib/i18n";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { formatPaid } from "@/lib/currency";
import { useNow } from "@/lib/clock";
import { merchantProductTitle } from "@/lib/merchant-content";

export function PublicFeedback({ merchantId, listingId }: { merchantId: string; listingId?: string }) {
  const { api } = useAuth();
  const { pick, dateLocale } = useT();
  const [result, setResult] = useState<FeedbackSummary>();
  useEffect(() => {
    const ctrl = new AbortController();
    api.feedback(merchantId, listingId, ctrl.signal).then(data => { if (!ctrl.signal.aborted) setResult(data); }).catch(() => {});
    return () => ctrl.abort();
  }, [api, merchantId, listingId]);
  if (!result) return null;
  return <section className="card mt-6 p-5">
    <h2 className="text-lg font-bold">{pick("Verified ratings","ការវាយតម្លៃដែលបានផ្ទៀងផ្ទាត់")}
      {result.count > 0 && <span className="ml-3 text-brand">★ {result.rating.toFixed(1)} ({result.count})</span>}</h2>
    {!result.count && <p className="text-sm text-muted">{pick("No reviews yet.","មិនទាន់មានការវាយតម្លៃ។")}</p>}
    {result.recent.map(r => <article key={r.id} className="mt-3 border-t border-border pt-3 text-sm">
      <span className="font-semibold text-brand">★ {r.rating}/5</span> · {new Date(r.createdAt).toLocaleDateString(dateLocale)}
      <p className="mt-1 break-words">{r.comment}</p></article>)}
  </section>;
}

export function DriverPin({ location }: { location: Pick<RideDriverLocation, "latitude" | "longitude" | "updatedAt"> }) {
  const { pick, dateLocale } = useT();
  const now = useNow();
  const node = useRef<HTMLDivElement>(null);
  const view = useRef<{ map: import("leaflet").Map; marker: import("leaflet").CircleMarker } | null>(null);
  const { latitude, longitude, updatedAt } = location;
  useEffect(() => {
    let active = true;
    void import("leaflet").then(L => {
      if (!active || !node.current) return;
      if (!view.current) {
        const map = L.map(node.current, { scrollWheelZoom: false }).setView([latitude,longitude], 16);
        L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { attribution: "© OpenStreetMap contributors" }).addTo(map);
        const marker = L.circleMarker([latitude,longitude], { color: "#047857", radius: 10, fillOpacity: 1 }).addTo(map);
        view.current = { map, marker };
      }
      view.current.marker.setLatLng([latitude, longitude]);
      view.current.map.panTo([latitude,longitude]);
    }).catch(() => {});
    return () => { active = false; };
  }, [latitude, longitude]);
  useEffect(() => () => { view.current?.map.remove(); view.current = null; }, []);
  return <div className="mt-4 space-y-2">
    <p className="text-sm font-semibold">{now - Date.parse(updatedAt) > 30000 ? pick("Location paused","ផ្អាកទីតាំង") : pick("Driver location","ទីតាំងអ្នកដឹក")} · {new Date(updatedAt).toLocaleTimeString(dateLocale)}</p>
    <div className="isolate h-56 overflow-hidden rounded-xl" ref={node} />
    <a className="text-sm text-brand underline" href={`https://www.openstreetmap.org/?mlat=${latitude}&mlon=${longitude}`} target="_blank" rel="noreferrer">{pick("Open map","បើកផែនទី")}</a>
  </div>;
}

function Invoice({ order, close }: { order: MerchantOrder; close: () => void }) {
  const { t, pick, lang, dateLocale } = useT();
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => { ref.current?.showModal(); }, []);
  return createPortal(<dialog ref={ref} onClose={close} className="order-invoice m-auto w-full max-w-xl rounded-2xl bg-surface p-6 text-foreground">
    <p className="text-sm font-bold text-brand">{order.service} · {order.merchantName}</p>
    <h2 className="my-2 text-2xl font-bold">{pick("Invoice","វិក្កយបត្រ")}</h2>
    <p className="break-all text-xs">#{order.id}</p>
    <p className="my-2 text-sm">{new Date(order.createdAt).toLocaleString(dateLocale)} · {t(`orders.status.${order.status}`)}</p>
    <p className="break-words text-sm">{order.deliveryAddress}</p>
    <dl className="my-5 space-y-3 border-y border-border py-4">
      {order.items.map(i => <div key={(i.choiceId ?? i.listingId) + (i.addOns ?? []).map(a => a.id).join("+")} className="flex justify-between gap-4"><dt>{i.quantity} × {merchantProductTitle(i.title,lang,order.service)} · {money(i.unitPrice)}</dt><dd>{money(i.lineTotal)}</dd></div>)}
      <div className="flex justify-between"><dt>{t("cart.subtotal")}</dt><dd>{money(order.subtotal)}</dd></div>
      <div className="flex justify-between"><dt>{pick("Discounts","បញ្ចុះតម្លៃ")}</dt><dd>−{money((order.discount ?? 0)+(order.codeDiscount ?? 0))}</dd></div>
      <div className="flex justify-between"><dt>{t("cart.deliveryFee")}</dt><dd>{money(order.deliveryFee)}</dd></div>
      <div className="flex justify-between font-bold"><dt>{t("cart.total")} · {order.paymentMethod}</dt><dd>{formatPaid(order.total,order.currency ?? "USD",order.exchangeRate)}</dd></div>
      {order.refundStatus && <div>{pick("Refund","សងប្រាក់")} · {order.refundStatus}</div>}
    </dl>
    <div className="flex flex-wrap gap-2 print:hidden">
      <button className="btn-primary" onClick={() => window.print()}>{pick("Print / Save PDF","បោះពុម្ព / រក្សា PDF")}</button>
      <button className="btn-outline" onClick={close}>{t("common.close")}</button>
    </div>
  </dialog>,document.body);
}

function ReviewForm({ order }: { order: MerchantOrder }) {
  const { t, pick } = useT();
  const { api } = useAuth();
  const [done, setDone] = useState<(string | null)[]>();
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    const ctrl = new AbortController();
    api.myFeedback(order.id,ctrl.signal).then(list => { if (!ctrl.signal.aborted) setDone(list); })
      .catch(err => { if (!ctrl.signal.aborted) setError(errorMessage(err,t)); });
    return () => ctrl.abort();
  }, [api,order.id,t]);
  const choices = [{ id: null, title: order.merchantName }, ...order.items.filter((item,i,list)=>list.findIndex(row=>row.listingId===item.listingId)===i).map(i => ({ id:i.listingId, title:i.title }))].filter(x => !done?.includes(x.id));
  async function submit(e: React.FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form = e.currentTarget, body = new FormData(form);
    const listingId = String(body.get("item")) || undefined;
    setBusy(true); setError("");
    try {
      await api.addFeedback({ orderId:order.id, listingId, rating:Number(body.get("rating")), comment:String(body.get("comment")) });
      form.reset(); setDone(prev => [...(prev ?? []),listingId ?? null]);
    } catch (e) { setError(errorMessage(e,t)); }
    finally { setBusy(false); }
  }
  return <form className="my-3 space-y-2" onSubmit={submit}>
    {error && <p role="alert">{error}</p>}
    {!done ? !error && t("common.loading") : !choices.length ? t("rides.reviewed") : <>
      <select name="item" className="input" aria-label={pick("Rate store or item","វាយតម្លៃហាង ឬទំនិញ")}>{choices.map(x => <option key={x.id ?? "shop"} value={x.id ?? ""}>{x.title}</option>)}</select>
      <select name="rating" className="input" aria-label={pick("Rating","ពិន្ទុ")}>{[5,4,3,2,1].map(n => <option key={n} value={n}>{"★".repeat(n)}</option>)}</select>
      <input className="input" name="comment" aria-label={t("rides.reviewPh")} placeholder={t("rides.reviewPh")} maxLength={1000} />
      <button className="btn-primary" disabled={busy}>{t("rides.submitReview")}</button>
    </>}
    {!!done?.length && <p role="status" className="text-sm text-brand">{t("rides.reviewed")} · {done.length}</p>}
  </form>;
}

export function CustomerOrderTools({order,guest}:{order:MerchantOrder;guest:boolean}) {
  const { api } = useAuth();
  const { t, pick } = useT();
  const [invoice,setInvoice] = useState(false);
  const [review,setReview] = useState(false);
  const [requested,setRequested] = useState(false);
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState("");
  const delivered = order.status === "Delivered";
  return <div className="mt-3 space-y-2">
    {order.planId && <p className="text-sm font-medium text-brand">Meal plan · {order.planId.slice(0,8)}</p>}
    {order.status==="Rejected" && !guest && <a href="/plus/shopping#replacements" className="text-brand underline">Find a replacement</a>}
    {order.driverLocation ? <DriverPin location={order.driverLocation} /> :
      order.driverId && !delivered && <p className="text-sm text-brand">{pick("Driver assigned. Waiting for GPS.","បានរកអ្នកដឹក។ កំពុងរង់ចាំ GPS។")}</p>}
    <div className="flex flex-wrap gap-2">
      {delivered && <button className="btn-outline text-sm" onClick={() => setInvoice(true)}>{pick("Invoice","វិក្កយបត្រ")}</button>}
      {delivered && !guest && <button className="btn-outline text-sm" aria-expanded={review} onClick={() => setReview(!review)}>{pick("Rate store & products","វាយតម្លៃហាង និងទំនិញ")}</button>}
    </div>
    {invoice && <Invoice order={order} close={() => setInvoice(false)} />}
    {review && <ReviewForm order={order} />}
    {order.refundStatus || requested ? <p className="text-sm" role="status">{pick("Refund","សងប្រាក់")} · {order.refundStatus ?? "Pending"} {order.refundAmount != null && "$"+order.refundAmount.toFixed(2)} {order.refundResponse}</p> :
      delivered && !guest && order.paymentMethod === "Wallet" && <details className="text-sm">
        <summary className="cursor-pointer text-brand">{pick("Request wallet refund","ស្នើសុំសងប្រាក់")}</summary>
        <form className="mt-2 flex flex-wrap gap-2" onSubmit={async e => {
          e.preventDefault(); setError(""); setBusy(true);
          try { await api.refund(order.id,String(new FormData(e.currentTarget).get("reason")), String(new FormData(e.currentTarget).get("line") || "")); setRequested(true); }
          catch (err) { setError(errorMessage(err,t)); } finally { setBusy(false); }
        }}>
          <select className="input" aria-label="Refund scope" name="line">
            <option value="">Full order</option>
            {order.items.map(i=>i.lineId && <option key={i.lineId} value={i.lineId}>{i.quantity} × {i.title} · after discounts</option>)}
          </select>
          <p>One request per order. Item refunds exclude delivery. Group orders require a full refund.</p>
          <input className="input" name="reason" required minLength={3} maxLength={500} placeholder={pick("Reason","មូលហេតុ")} aria-label={pick("Reason","មូលហេតុ")} />
          <button className="btn-outline" disabled={busy}>{pick("Submit","ផ្ញើ")}</button>{error && <p role="alert">{error}</p>}
        </form>
      </details>}
  </div>;
}
