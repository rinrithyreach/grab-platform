"use client";

import { useEffect, useState } from "react";
import type { MerchantOffer, MerchantStorefront, PlaceOrderRequest } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { money } from "@/lib/brand";
import { merchantProductText } from "@/lib/merchant-content";
import { refreshWhileVisible } from "@/lib/visible-refresh";

type Item = PlaceOrderRequest["items"][number];

export function useGroupStore(id: string) {
  const { api } = useAuth();
  const { t } = useT();
  const [store, setStore] = useState<MerchantStorefront>();
  const [error, setError] = useState("");
  useEffect(() => refreshWhileVisible(async signal => {
    try {
      const result = await api.merchantStorefront(id, signal);
      if (!signal.aborted) { setStore(result); setError(""); }
    } catch (e) { if (!signal.aborted) setError(errorMessage(e, t)); }
  }, 30000), [api, id, t]);
  return { store, error };
}

export default function GroupMenu({ id, add }: { id: string; add: (item: Item) => void }) {
  const { t, pick } = useT();
  const { store, error } = useGroupStore(id);
  const [selected, select] = useState("");
  const offer = store?.listings.find(item => item.id === selected) ?? store?.listings[0];
  return <section className="card min-w-0 space-y-4 p-5">
    <h2 className="text-lg font-bold">{pick("Choose your food", "ជ្រើសអាហាររបស់អ្នក")}</h2>
    {error ? <p role="alert">{error}</p> : !store ? t("common.loading") :
      !offer || store.merchant.isOpen === false ? t("merchant.unavailable") :
      <>
        <select className="input" aria-label={t("merchant.offers")} value={offer.id} onChange={e => select(e.target.value)}>
          {store.listings.map(item => <option key={item.id} value={item.id}>{item.title} · {money(item.price)}</option>)}
        </select>
        <Customize key={offer.id} offer={offer} add={add} />
      </>}
  </section>;
}

function Customize({ offer, add }: { offer: MerchantOffer; add: (item: Item) => void }) {
  const { t, pick, lang } = useT();
  const [variant, choose] = useState("");
  const [extras, change] = useState<string[]>([]);
  const choice = offer.choices?.find(v => v.id === variant);
  const stock = choice ? choice.stock : offer.stock;
  const options = offer.addOns ?? [];
  const selected = options.filter(a => extras.includes(a.id));
  const amount = selected.reduce((total, a) => total + a.price, choice?.price ?? offer.price);
  const { title, description } = merchantProductText(offer.title, offer.description, offer.merchant.service, lang);
  return <>
    <div className="flex items-start gap-3">
      {/* eslint-disable-next-line @next/next/no-img-element */}
      <img src={offer.imageUrl} alt="" className="size-20 rounded-xl object-cover" />
      <div><h3 className="font-semibold">{title}</h3><p className="text-sm text-muted">{description}</p></div>
    </div>
    {!!offer.choices?.length && <select className="input" aria-label={pick("Size or variant", "ទំហំ ឬជម្រើស")} value={variant} onChange={e => choose(e.target.value)}>
      <option value="">{pick("Standard", "ធម្មតា")} · {money(offer.price)}</option>
      {offer.choices.map(v => <option key={v.id} value={v.id} disabled={!v.stock}>{v.name} · {money(v.price)}</option>)}
    </select>}
    {[...new Set(options.map(a => a.group?.toLowerCase() || ""))].map(group => {
      const items = options.filter(a => (a.group?.toLowerCase() || "") === group);
      return <fieldset key={group} className="flex flex-wrap gap-2 text-sm">
        <legend className="mb-2 font-medium">{items[0].group || pick("Extras", "បន្ថែម")}</legend>
        {items.map(a => <button type="button" key={a.id} aria-pressed={extras.includes(a.id)}
          className="rounded-full border border-border px-3 py-2 aria-pressed:border-brand aria-pressed:bg-brand-soft aria-pressed:text-brand"
          onClick={() => change(ids => ids.includes(a.id) ? ids.filter(id => id !== a.id) :
            [...ids.filter(id => !group || !items.some(i => i.id === id)), a.id])}>
          {extras.includes(a.id) && "✓ "}{a.name}{a.price > 0 && " +" + money(a.price)}
        </button>)}
      </fieldset>;
    })}
    <button className="btn-primary w-full" type="button" disabled={stock === 0 || (!!variant && !choice)}
      onClick={() => add({ listingId: offer.id, choiceId: choice?.id, addOnIds: selected.map(a => a.id), quantity: 1 })}>
      {stock === 0 ? t("wish.unavailable") : pick("Add to my share", "បន្ថែមទៅចំណែកខ្ញុំ") + " · " + money(amount)}
    </button>
  </>;
}
