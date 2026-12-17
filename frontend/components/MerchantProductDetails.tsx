"use client";

import { PublicFeedback } from "./OrderTools";

import { refreshWhileVisible } from "@/lib/visible-refresh";
import { useEffect, useState } from "react";
import { ApiError, type MerchantOffer } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import BackButton from "./BackButton";
import FoodProductDetails from "./FoodProductDetails";
import ExpressProductDetails from "./ExpressProductDetails";
import { useWishlist, watchForRestock } from "@/lib/wishlist";
import { toast } from "@/lib/toast";
import { ProductDetailSkeleton } from "./Skeleton";

export default function MerchantProductDetails({ merchantId, listingId }: { merchantId: string; listingId: string }) {
  const { api,user } = useAuth();
  useEffect(()=>{
    if(user?.role==="Customer") void api.post("plus/events",{listingId,added:false}).catch(()=>{});
  },[api,user?.role,listingId]);
  const { t, pick } = useT();
  const [extraIds, setExtraIds] = useState<string[]>([]);
  const [selection, choose] = useState("");
  const [photo, show] = useState("");
  const [offer, setOffer] = useState<MerchantOffer | null>(null);
  const [others, setOthers] = useState<MerchantOffer[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<"missing" | "network" | null>(null);
  const [retry, setRetry] = useState(0);
  const watching = useWishlist().some((item) => item.listingId === listingId);

  useEffect(() => refreshWhileVisible(signal =>
    api.merchantStorefront(merchantId, signal).then((store) => {
      if (signal.aborted) return;
      const product = store.listings.find((listing) => listing.id === listingId) ?? null;
      setOffer(product);
      setOthers(store.listings);
      setError(product ? null : "missing");
    }).catch((err) => {
      if (signal.aborted) return;
      setOffer(null);
      setError(err instanceof ApiError && err.status === 404 ? "missing" : "network");
    }).finally(() => { if (!signal.aborted) setLoading(false); })
  ), [api, merchantId, listingId, retry]);

  if (loading) return <ProductDetailSkeleton />;
  if (!offer) return <div className="mx-auto max-w-5xl space-y-5 px-4 py-10">
    <BackButton href={`/partners/${merchantId}`} />
    <p role="alert">{t(error === "missing" ? "partner.productUnavailable" : "merchant.unavailable")}</p>
    {error === "network" && <button type="button" className="btn-outline" onClick={() => { setLoading(true); setRetry((n) => n + 1); }}>{t("merchant.retry")}</button>}
    {/* Sold out (unpublished) products can be watched for a restock alert. */}
    {error === "missing" && (watching
      ? <p role="status" className="flex items-center gap-2 font-semibold text-brand"><span aria-hidden>🔔</span>{t("wish.watching")}</p>
      : <button type="button" className="btn-primary" onClick={() => { watchForRestock(merchantId, listingId); toast(t("wish.watching")); }}>🔔 {t("wish.notifyBack")}</button>)}
  </div>;

  const Product = offer.merchant.service === "GrabFood" ? FoodProductDetails : ExpressProductDetails;
  const variant = offer.choices?.find(x => x.id === selection);
  const main = offer.gallery?.includes(photo) ? api.productPhoto(photo) : offer.imageUrl;
  const options = offer.addOns ?? [];
  const extras = options.filter(a => extraIds.includes(a.id));
  const base = variant ? { ...offer, title: offer.title+" · "+variant.name, price: variant.price, stock: variant.stock } : offer;
  const cartKey = offer.id + (variant ? ":" + variant.id : "") + extras.map(a => "+" + a.id).sort().join("");
  const shown = { ...base, imageUrl: main, cartKey,
    title: base.title + (extras.length ? " · " + extras.map(a => a.name).join(", ") : ""),
    price: Math.round(extras.reduce((sum, a) => sum + a.price, base.price) * 100) / 100 };
  const groups = [...new Set(options.map(a => a.group?.toLowerCase() || ""))];
  return <>
    {(options.length > 0 || !!offer.choices?.length || !!offer.gallery?.length || offer.merchant.isOpen === false) && <section className="card mx-auto mt-5 max-w-5xl space-y-3 p-4">
      {offer.merchant.isOpen === false && <p className="font-semibold text-amber-700">{pick("Closed now. Check the opening hours before ordering.","ហាងកំពុងបិទ។ សូមពិនិត្យម៉ោងបើក។")}</p>}
      {!!offer.choices?.length && <div className="flex flex-wrap gap-2">
        <button className={!variant ? "btn-primary" : "btn-outline"} onClick={()=>choose("")}>{pick("Standard","ធម្មតា")} · ${offer.price.toFixed(2)}</button>
        {offer.choices.map(v=><button key={v.id} disabled={!v.stock} className={variant?.id===v.id ? "btn-primary" : "btn-outline"} onClick={()=>choose(v.id)}>
          {v.name} · ${v.price.toFixed(2)} {!v.stock && t("wish.unavailable")}
        </button>)}
      </div>}
      {groups.map(group => {
        const items = options.filter(a => (a.group?.toLowerCase() || "") === group);
        return <fieldset key={group} className="border-t border-border pt-3">
          <legend className="pr-3 font-semibold">{items[0].group || pick("Extras", "បន្ថែម")} <span className="text-xs font-normal text-muted">{group ? pick("Choose up to one", "ជ្រើសរើសមួយ") : pick("Optional", "មិនចាំបាច់")}</span></legend>
          <div className="flex flex-wrap gap-2">{items.map(a => {
            const selected = extraIds.includes(a.id);
            return <button type="button" key={a.id} aria-pressed={selected}
              className="rounded-full border border-border px-4 py-2 text-sm font-semibold aria-pressed:border-brand aria-pressed:bg-brand-soft aria-pressed:text-brand"
              onClick={() => setExtraIds(current => selected ? current.filter(id => id !== a.id)
                : [...current.filter(id => !group || !items.some(x => x.id === id)), a.id])}>
              {selected && "✓ "}{a.name}{a.price > 0 && " +$" + a.price.toFixed(2)}
            </button>;
          })}</div>
        </fieldset>;
      })}
      {!!offer.gallery?.length && <div className="flex gap-2 overflow-x-auto">{["",...offer.gallery].map((id,index)=>
        <button key={id} aria-pressed={photo===id} onClick={()=>show(id)} className="shrink-0 rounded-xl border-2 border-transparent aria-pressed:border-brand">
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img className="size-16 rounded-lg object-cover" src={id ? api.productPhoto(id) : offer.imageUrl} alt={offer.title+" "+(index+1)}/>
        </button>)}</div>}
    </section>}
    <Product key={cartKey+photo} offer={shown} others={others} />
    <div className="mx-auto max-w-5xl px-4 pb-28"><PublicFeedback merchantId={merchantId} listingId={listingId} /></div></>;
}
