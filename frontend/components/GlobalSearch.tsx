"use client";

/** Home-page search across restaurants and dishes, in English or Khmer. */
import Image from "next/image";
import Link from "next/link";
import { useEffect, useId, useState } from "react";
import { money } from "@/lib/brand";
import { STORES } from "@/lib/catalog";
import { useT } from "@/lib/i18n";
import { matchesSearch } from "@/lib/search";
import { useAuth } from "@/lib/auth";
import type { MerchantOffer } from "@/lib/api";
import { merchantProductTitle, translatedSearch } from "@/lib/merchant-content";
import Icon from "./Icon";

const MAX_STORES = 4;
const MAX_ITEMS = 6;
/** One-tap suggestions: the most common cuisines in the catalog, so every suggestion has results. */
const POPULAR = (() => {
  const counts = new Map<string, { en: string; km?: string; n: number }>();
  for (const s of STORES.filter((x) => x.kind === "food")) {
    const entry = counts.get(s.cuisine) ?? { en: s.cuisine, km: s.km?.cuisine, n: 0 };
    entry.n++; counts.set(s.cuisine, entry);
  }
  return [...counts.values()].sort((a, b) => b.n - a.n).slice(0, 5);
})();

export default function GlobalSearch({ className = "mx-auto mt-10 max-w-3xl px-4" }: { className?: string }) {
  const { t, pick, lang } = useT();
  const { api } = useAuth();
  const [q, setQ] = useState("");
  const resultsId = useId();
  const query = q.trim();
  const [result, setResult] = useState<{ query: string; rows: MerchantOffer[]; error?: boolean }>();
  useEffect(() => {
    if (!query) return;
    const ctrl = new AbortController();
    const timer = setTimeout(async () => {
      try {
        const groups = await Promise.all([query, ...translatedSearch(query)].map(term => api.searchOffers(term, ctrl.signal)));
        if (!ctrl.signal.aborted) setResult({ query, rows: [...new Map(groups.flat().map(row => [row.id, row])).values()] });
      } catch { if (!ctrl.signal.aborted) setResult({ query, rows: [], error: true }); }
    }, 250);
    return () => { ctrl.abort(); clearTimeout(timer); };
  }, [query, api]);
  const live = result?.query === query ? result : null;

  const stores = query ? STORES.filter((s) => s.kind === "food" && matchesSearch(query, s.name, s.cuisine, s.km?.cuisine)).slice(0, MAX_STORES) : [];
  const items = query
    ? STORES.filter((s) => s.kind === "food").flatMap((s) => s.items.filter((i) => matchesSearch(query, i.name, i.km?.name)).map((i) => ({ store: s, item: i }))).slice(0, MAX_ITEMS)
    : [];

  return (
    <section className={className} role="search">
      <label htmlFor="global-search" className="sr-only">{t("search.label")}</label>
      <div className="relative">
        <span className="pointer-events-none absolute left-4 top-1/2 -translate-y-1/2 text-muted"><Icon name="search" /></span>
        <input
          id="global-search"
          type="search" maxLength={120}
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder={t("search.placeholder")}
          aria-controls={resultsId}
          className="home-search input h-14 rounded-2xl pl-12 text-base"
          autoComplete="off"
        />
      </div>
      {!query && POPULAR.length > 0 && <div className="mt-3 flex flex-wrap items-center gap-2 text-sm">
        <span className="text-muted">{t("home.popular")}</span>
        {POPULAR.map((p) => { const label = pick(p.en, p.km); return <button key={p.en} type="button" onClick={() => setQ(label)} className="rounded-full border border-border bg-surface px-3 py-1 font-medium transition hover:border-brand hover:text-brand">{label}</button>; })}
      </div>}

      <div id={resultsId} aria-live="polite">
        {query && (
          <div className="card mt-3 p-2">
            {!live ? <p className="p-3 text-sm text-muted">{t("common.loading")}</p> :
              live.error ? <p className="p-3 text-sm text-muted">{t("merchant.unavailable")}</p> :
              live.rows.length > 0 && <div>
                <h2 className="px-3 py-2 text-xs font-semibold uppercase tracking-wider text-muted">{pick("Local merchants", "អាជីវករក្នុងស្រុក")}</h2>
                {live.rows.slice(0, 8).map(row => <div key={row.id} className="flex items-center justify-between gap-3 rounded-xl px-3 py-2 hover:bg-brand-soft">
                  <div className="min-w-0">
                    <Link href={`/partners/${row.merchant.id}/products/${row.id}`} className="block truncate font-semibold hover:underline">{merchantProductTitle(row.title, lang, row.merchant.service)}</Link>
                    <Link href={`/partners/${row.merchant.id}`} className="text-sm text-muted hover:underline">{row.merchant.businessName} · {row.merchant.service}</Link>
                  </div>
                  <span className="shrink-0 text-sm font-bold text-brand">{row.stock === 0 ? pick("Sold out","អស់ពីស្តុក") : money(row.price)}</span>
                </div>)}
              </div>}
            {live && !live.error && !live.rows.length && !stores.length && !items.length && <p className="p-4 text-center text-muted">{t("search.none", { q: q.trim() })}</p>}

            {stores.length > 0 && (
              <>
                <p className="px-3 pb-1 pt-2 text-xs font-semibold uppercase tracking-wider text-muted">{t("search.stores")}</p>
                <ul>
                  {stores.map((s) => (
                    <li key={s.id}>
                      <Link href={`/store/${s.id}`} className="flex items-center gap-3 rounded-xl px-3 py-2.5 hover:bg-brand-soft">
                        <span className="grid h-10 w-10 shrink-0 place-items-center rounded-lg bg-brand-soft text-xl" aria-hidden>{s.emoji}</span>
                        <span className="min-w-0">
                          <span className="block font-semibold">{s.name}</span>
                          <span className="block text-sm text-muted">{pick(s.cuisine, s.km?.cuisine)} · ⭐ {s.rating.toFixed(1)}</span>
                        </span>
                      </Link>
                    </li>
                  ))}
                </ul>
              </>
            )}

            {items.length > 0 && (
              <>
                <p className="px-3 pb-1 pt-3 text-xs font-semibold uppercase tracking-wider text-muted">{t("search.items")}</p>
                <ul>
                  {items.map(({ store, item }) => (
                    <li key={`${store.id}-${item.id}`}>
                      <Link href={`/store/${store.id}`} className="flex items-center gap-3 rounded-xl px-3 py-2.5 hover:bg-brand-soft">
                        <span className="relative grid h-10 w-10 shrink-0 place-items-center overflow-hidden rounded-lg bg-brand-soft text-xl" aria-hidden>{item.photo ? <Image src={item.photo.src} alt="" fill sizes="40px" className="object-cover" /> : item.emoji}</span>
                        <span className="min-w-0 flex-1">
                          <span className="block truncate font-medium">{pick(item.name, item.km?.name)}</span>
                          <span className="block truncate text-sm text-muted">{store.name}</span>
                        </span>
                        <span className="shrink-0 font-semibold text-brand">{money(item.price)}</span>
                      </Link>
                    </li>
                  ))}
                </ul>
              </>
            )}
          </div>
        )}
      </div>
    </section>
  );
}
