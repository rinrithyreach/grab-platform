"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import type { MerchantStore } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import { merchantCategory } from "@/lib/merchant-content";
import { matchesSearch } from "@/lib/search";
import { matchCategory, storePromotionLabel } from "@/lib/store-promotions";
import Select from "./Select";
import { OfferGridSkeleton } from "./Skeleton";

type Sort = "recommended" | "rating" | "price";

/**
 * Restaurants from the database (GET /api/merchants/stores): the sample restaurants and every approved
 * GrabFood partner. `initialCategory` pre-selects a category, e.g. from the home page (/food?category=Pizza).
 */
export default function PartnerStoreBrowser({ initialCategory }: { initialCategory?: string }) {
  const { api } = useAuth();
  const { t, pick, lang } = useT();
  const [stores, setStores] = useState<MerchantStore[] | null>(null);
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState<string | null>(null);
  const [sort, setSort] = useState<Sort>("recommended");

  useEffect(() => {
    const ctrl = new AbortController();
    api.stores("GrabFood", ctrl.signal)
      .then((rows) => { if (!ctrl.signal.aborted) { setStores(rows); setError(false); } })
      .catch(() => { if (!ctrl.signal.aborted) setError(true); });
    return () => ctrl.abort();
  }, [api, retry]);

  if (error && !stores) return (
    <div className="card p-6 text-center" role="alert">
      <p className="font-semibold">{pick("Restaurants could not be loaded.", "មិនអាចផ្ទុកភោជនីយដ្ឋានបានទេ។")}</p>
      <button type="button" className="btn-outline mt-3" onClick={() => { setError(false); setRetry((n) => n + 1); }}>{pick("Try again", "ព្យាយាមម្ដងទៀត")}</button>
    </div>
  );
  if (!stores) return <OfferGridSkeleton />;

  const categories = [...new Set(stores.map((s) => s.merchant.category).filter(Boolean))];
  // Until a chip is pressed, the ?category= from the link decides (it may only match once the stores load).
  const selected = category ?? matchCategory(categories, initialCategory);
  const results = stores.filter((s) => (selected === "All" || s.merchant.category === selected) &&
    matchesSearch(query, s.merchant.businessName, s.merchant.category, merchantCategory(s.merchant.category, "km"), s.merchant.description));
  if (sort === "rating") results.sort((a, b) => (b.rating ?? -1) - (a.rating ?? -1) || b.reviews - a.reviews);
  if (sort === "price") results.sort((a, b) => a.fromPrice - b.fromPrice);
  // Open stores first, keeping the chosen order within each group.
  results.sort((a, b) => Number(b.merchant.isOpen !== false) - Number(a.merchant.isOpen !== false));

  return (
    <div>
      <div className="flex flex-col gap-3 sm:flex-row">
        <input
          type="search" className="input sm:max-w-sm" value={query} onChange={(e) => setQuery(e.target.value)}
          aria-label={pick("Search restaurants", "ស្វែងរកភោជនីយដ្ឋាន")} placeholder={pick("Search restaurants…", "ស្វែងរកភោជនីយដ្ឋាន…")}
        />
        <Select<Sort>
          className="sm:w-48" label={t("browse.sort")} value={sort} onChange={setSort}
          options={[
            { value: "recommended", label: t("browse.recommended") },
            { value: "rating", label: t("browse.rating") },
            { value: "price", label: pick("Lowest price", "តម្លៃទាបបំផុត") },
          ]}
        />
      </div>

      {categories.length > 1 && (
        <div role="group" aria-label={pick("Restaurant categories", "ប្រភេទភោជនីយដ្ឋាន")} className="no-scrollbar -mx-4 mt-4 flex gap-2 overflow-x-auto px-4 pb-1">
          {["All", ...categories].map((value) => (
            <button
              key={value} type="button" onClick={() => setCategory(value)} aria-pressed={selected === value}
              className={`shrink-0 whitespace-nowrap rounded-full border px-4 py-1.5 text-sm font-medium transition-colors ${
                selected === value ? "border-brand bg-brand text-white dark:text-background" : "border-border bg-surface hover:bg-brand-soft"
              }`}
            >
              {value === "All" ? t("browse.all") : merchantCategory(value, lang)}
            </button>
          ))}
        </div>
      )}

      {!stores.length ? (
        <p className="mt-10 text-center text-muted">{pick("No restaurants are open for orders yet.", "មិនទាន់មានភោជនីយដ្ឋានទទួលការបញ្ជាទិញទេ។")}</p>
      ) : results.length ? (
        <ul aria-label={pick("Restaurants", "ភោជនីយដ្ឋាន")} className="mt-6 grid grid-cols-2 gap-3 sm:gap-5 lg:grid-cols-3">
          {results.map((store, i) => <li key={store.merchant.id} className="min-w-0"><PartnerStoreCard store={store} priority={i < 2} /></li>)}
        </ul>
      ) : (
        <p className="mt-10 text-center text-muted">{t("browse.noMatches")}</p>
      )}
    </div>
  );
}

export function PartnerStoreCard({ store, priority = false }: { store: MerchantStore; priority?: boolean }) {
  const { pick, lang } = useT();
  const { merchant } = store;
  const closed = merchant.isOpen === false;
  const deal = store.promotions.map((p) => storePromotionLabel(p, pick, money)).join(" · ");
  return (
    <Link href={`/partners/${merchant.id}`} className="store-card card group block min-w-0 overflow-hidden">
      <div className={`store-card-photo relative aspect-4/3 overflow-hidden bg-brand-soft ${closed ? "grayscale" : ""}`}>
        {/* Store photos are served by the API rather than the Next image host. */}
        {/* eslint-disable-next-line @next/next/no-img-element */}
        {store.coverUrl && <img src={store.coverUrl} alt="" loading={priority ? "eager" : "lazy"} fetchPriority={priority ? "high" : undefined} className="h-full w-full object-cover transition-transform duration-300 group-hover:scale-105" />}
        {closed ? (
          <span className="absolute inset-x-0 bottom-0 bg-black/70 px-3 py-1.5 text-center text-sm font-semibold text-white">{pick("Closed now", "បិទឥឡូវ")}</span>
        ) : deal && (
          <span className="store-promo absolute bottom-2 left-2 max-w-[calc(100%-1rem)] truncate rounded-lg bg-surface/95 px-2 py-1 text-[10px] font-bold text-brand backdrop-blur sm:bottom-3 sm:left-3 sm:text-xs">{deal}</span>
        )}
      </div>
      <div className="space-y-1 p-3 sm:p-4">
        <h3 className="line-clamp-1 font-bold sm:text-lg">{merchant.businessName}</h3>
        <p className="line-clamp-1 text-xs text-muted sm:text-sm">
          {merchantCategory(merchant.category, lang)}
          {" · "}
          {store.rating === null ? pick("New", "ថ្មី") : <span aria-label={pick(`Rated ${store.rating} from ${store.reviews} reviews`, `ពិន្ទុ ${store.rating} ពីការវាយតម្លៃ ${store.reviews}`)}>★ {store.rating.toFixed(1)} ({store.reviews})</span>}
        </p>
        <p className="text-sm font-semibold text-brand">{pick(`From ${money(store.fromPrice)}`, `ចាប់ពី ${money(store.fromPrice)}`)}</p>
      </div>
    </Link>
  );
}
