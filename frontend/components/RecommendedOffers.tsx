"use client";

import { useEffect, useState } from "react";
import { useAuth } from "@/lib/auth";
import type { MerchantOffer } from "@/lib/api";
import { useT } from "@/lib/i18n";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import MerchantOfferCard from "./MerchantOfferCard";

export default function RecommendedOffers() {
  const { api, user } = useAuth();
  const { pick } = useT();
  const owner = user?.role === "Customer" ? user.id : undefined;
  const [result, setResult] = useState<{ owner: string; personalized: boolean; offers: MerchantOffer[] }>();
  useEffect(() => {
    if (!owner) return;
    return refreshWhileVisible(async signal => {
      try {
        const next = await api.recommendations(signal);
        if (!signal.aborted) setResult({ owner, ...next });
      } catch {
        // The rest of the storefront works independently of personalized offers.
        if (!signal.aborted) setResult(undefined);
      }
    }, 120000);
  }, [api, owner]);
  if (!owner || result?.owner !== owner || !result.offers.length) return null;
  return <section className="mx-auto mt-8 max-w-6xl px-4" aria-labelledby="recommendations-title">
    <h2 id="recommendations-title" className="text-2xl font-bold">{result.personalized
      ? pick("Picked for you", "ណែនាំសម្រាប់អ្នក") : pick("Discover local shops", "ស្វែងរកហាងក្នុងតំបន់")}</h2>
    <p className="mt-1 text-sm text-muted">{result.personalized
      ? pick("Based on your delivered orders", "ផ្អែកលើការបញ្ជាទិញដែលបានដឹកជញ្ជូនរួច")
      : pick("Popular and newly listed items", "ផលិតផលពេញនិយម និងថ្មីៗ")}</p>
    <div className="mt-4 flex snap-x gap-4 overflow-x-auto pb-3">{result.offers.map(offer =>
      <div key={offer.id} className="w-[68%] shrink-0 snap-start sm:w-[calc((100%-2rem)/3)] lg:w-[calc((100%-3rem)/4)]">
        <MerchantOfferCard offer={offer} compact />
      </div>)}</div>
  </section>;
}
