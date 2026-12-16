"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { errorMessage, useAuth } from "@/lib/auth";
import type { StoreQuote } from "@/lib/api";
import { useT } from "@/lib/i18n";
import { money } from "@/lib/brand";
import { isValidAddress } from "@/lib/cart";
import { readDeviceRideLocation } from "@/lib/merchant-location";
import { clearSubmittedPartnerCart, partnerGroups, partnerOrderItem, setPartnerQty, type PartnerCart } from "@/lib/partner-cart";
import { toast } from "@/lib/toast";
import FoodLocation, { type Point } from "./FoodLocation";
import DeliveryAddressField from "./DeliveryAddressField";
import BackButton from "./BackButton";

export default function MultiCheckout({ cart }: { cart: PartnerCart }) {
  const { api, user } = useAuth();
  const { pick, t } = useT();
  const router = useRouter();
  const groups = useMemo(() => partnerGroups(cart), [cart]);
  const [address, setAddress] = useState("");
  const [note, setNote] = useState("");
  const [invalid, setInvalid] = useState(false);
  const [detecting, setDetecting] = useState(false);
  const [point, setPoint] = useState<Point>({ latitude: "", longitude: "" });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [revision, refresh] = useState(0);
  const [result, setResult] = useState<{ key: string; quotes?: StoreQuote[]; error?: string }>();
  const key = JSON.stringify([groups, point, revision]);
  const current = result?.key === key ? result : undefined;
  const quotes = current?.quotes;
  const stores = useMemo(() => groups.map(g => ({ merchantId: g.merchantId, items: g.lines.map(partnerOrderItem) })), [groups]);
  const coordinates = useMemo(() => point.latitude && point.longitude ?
    { deliveryLatitude: Number(point.latitude), deliveryLongitude: Number(point.longitude) } : {}, [point]);
  const ids = JSON.stringify(stores.map(s => s.merchantId));
  const [locations, setLocations] = useState<{ ids: string; required: boolean }>();
  const required = locations?.ids === ids ? locations.required : undefined;
  const customer = user?.role === "Customer";

  useEffect(() => {
    if (!customer) return;
    const ctrl = new AbortController();
    const list: string[] = JSON.parse(ids);
    Promise.all(list.map(id => api.merchantStorefront(id, ctrl.signal))).then(shops => {
      if (!ctrl.signal.aborted) setLocations({ ids, required: shops.some(({ merchant: m }) =>
        m.service === "GrabFood" && m.pickupLatitude != null && m.pickupLongitude != null) });
    }).catch(() => {
      // Let the quote endpoint report unavailable stores and validate the delivery point.
      if (!ctrl.signal.aborted) setLocations({ ids, required: true });
    });
    return () => ctrl.abort();
  }, [api, customer, ids, revision]);

  useEffect(() => {
    if (!customer || required === undefined || (required && coordinates.deliveryLatitude == null)) return;
    const ctrl = new AbortController();
    const timer = setTimeout(async () => {
      try {
        const quotes = await api.quoteMulti({ stores, ...coordinates }, ctrl.signal);
        if (!ctrl.signal.aborted) setResult({ key, quotes });
      } catch (e) {
        if (!ctrl.signal.aborted) setResult({ key, error: errorMessage(e, t) });
      }
    }, 220);
    return () => { clearTimeout(timer); ctrl.abort(); };
  }, [api, coordinates, customer, key, required, stores, t]);

  const total = quotes?.reduce((sum, q) => sum + q.total, 0) ?? 0;
  async function pay() {
    if (!quotes || busy || detecting) return;
    if (!isValidAddress(address)) { setInvalid(true); document.getElementById("multi-address")?.focus(); return; }
    setBusy(true);
    setError("");
    try {
      const orders = await api.placeMulti({
        stores: stores.map((s, i) => ({ ...s, expectedTotal: quotes[i].total })),
        deliveryAddress: address.trim(), note: note.trim(), ...coordinates,
      });
      clearSubmittedPartnerCart(cart);
      toast(pick(`Paid for ${orders.length} orders`, `បានទូទាត់សម្រាប់ ${orders.length} ការបញ្ជាទិញ`));
      router.push("/orders?partner=" + orders[0].id);
    } catch (e) {
      setError(errorMessage(e, t));
      refresh(n => n + 1);
      setBusy(false);
    }
  }

  return <div className="mx-auto max-w-5xl space-y-5 px-4 py-8">
    <BackButton href="/food" />
    <header>
      <h1 className="text-3xl font-bold">{pick("Multi-store checkout", "ទូទាត់ពីច្រើនហាង")}</h1>
      <p className="mt-2 text-sm text-muted">{pick("One wallet payment for up to four stores. Each store delivers separately to the same address.",
        "ទូទាត់តែម្តងតាមកាបូបលុយសម្រាប់ហាងរហូតដល់បួន។ ហាងនីមួយៗដឹកដោយឡែកទៅអាសយដ្ឋានដូចគ្នា។")}</p>
    </header>
    <div className="grid items-start gap-5 md:grid-cols-[1.2fr_1fr]">
      <div className="space-y-4">
        {groups.map((group, index) => {
          const quote = quotes?.[index];
          return <section className="card space-y-3 p-5" key={group.merchantId}>
            <Link className="font-bold hover:text-brand" href={"/partners/" + group.merchantId}>{quote?.merchantName ?? group.merchantName} →</Link>
            {group.lines.map((line, i) => {
              const item = quote?.items[i];
              return <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-3" key={line.listingId}>
                <div className="min-w-0 flex-1 break-words"><p className="font-medium">{item?.title ?? line.title}</p>
                  <p className="text-sm text-muted">{money(item?.unitPrice ?? line.price)} × {line.qty}</p>
                </div>
                <div className="flex items-center gap-2">
                  <button className="btn-outline h-9 w-9" disabled={busy} aria-label={t("store.decrease")} onClick={() => setPartnerQty(line.listingId, line.qty - 1)}>−</button>
                  {line.qty}
                  <button className="btn-outline h-9 w-9" disabled={busy || line.qty >= Math.min(line.stock ?? 50, 50)} aria-label={t("store.increase")} onClick={() => setPartnerQty(line.listingId, line.qty + 1)}>+</button>
                </div>
              </div>;
            })}
            {quote && <div className="space-y-1 border-t border-border pt-3 text-sm">
              {!!quote.discount && <p className="flex justify-between text-brand">{pick("Discount", "បញ្ចុះតម្លៃ")}<span>−{money(quote.discount)}</span></p>}
              <p className="flex justify-between text-muted">{t("cart.deliveryFee")}<span>{money(quote.deliveryFee)}</span></p>
              <p className="flex justify-between font-bold">{t("cart.total")}<span>{money(quote.total)}</span></p>
            </div>}
          </section>;
        })}
        <Link href="/assistant" className="btn-outline">{pick("Find more products", "ស្វែងរកផលិតផលបន្ថែម")}</Link>
      </div>
      <form className="card space-y-4 p-5" onSubmit={e => { e.preventDefault(); void pay(); }}>
        <DeliveryAddressField id="multi-address" value={address} onChange={value => {
          setAddress(value);
          const gps = readDeviceRideLocation(value.split(" · ").at(-1) ?? "");
          if (gps) setPoint({ latitude: String(gps.latitude), longitude: String(gps.longitude) });
        }} invalid={invalid} onInvalidChange={setInvalid} onDetectingChange={setDetecting} disabled={busy} />
        {required && <FoodLocation value={point} onChange={setPoint} />}
        <label className="block text-sm font-semibold">{pick("Note for all stores", "កំណត់ចំណាំសម្រាប់គ្រប់ហាង")}
          <textarea className="input mt-1" maxLength={500} value={note} onChange={e => setNote(e.target.value)} disabled={busy} />
        </label>
        <Link href="/wallet" className="block text-sm text-brand underline">{pick("Merchant wallet · USD", "កាបូបលុយហាង · USD")}</Link>
        {!customer && <Link href="/login" className="btn-outline">{t("nav.login")}</Link>}
        {(current?.error || error) && <p role="alert" className="text-sm text-red-600">{current?.error ?? error}</p>}
        {current?.error && <button type="button" className="btn-outline" onClick={() => refresh(n => n + 1)}>{pick("Refresh prices", "ពិនិត្យតម្លៃឡើងវិញ")}</button>}
        <button type="submit" disabled={!quotes || busy || detecting} className="btn-primary w-full">
          {busy ? t("partner.placing") : quotes ? pick("Pay ", "ទូទាត់ ") + money(total) :
            required && coordinates.deliveryLatitude == null ? pick("Choose a delivery point", "ជ្រើសទីតាំងដឹកជូន") : pick("Review prices", "ពិនិត្យតម្លៃ")}
        </button>
      </form>
    </div>
  </div>;
}
