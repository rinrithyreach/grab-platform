"use client";

import Link from "next/link";
import { useState } from "react";
import { ApiError, type MerchantOffer, type MultiCheckout } from "@/lib/api";
import { Card, grid, usd, useTask } from "@/components/Plus";
import { PLACES } from "@/lib/places";
import { alternatives, baskets, week } from "@/lib/shopping-plans";
import { addPartnerItem, useShop } from "@/lib/cart";
import { usePartnerCart } from "@/lib/partner-cart";

type Basket = { offers: MerchantOffer[]; total: number; delivery: number; discount: number; code?: string | null };
function Product({ offer: o }: { offer: MerchantOffer }) {
  return (
    <Link href={"/partners/" + o.merchant.id + "/products/" + o.id} className="block font-medium text-brand">
      {o.title} · {usd(o.price)}
      <span className="block text-sm text-muted">{o.merchant.businessName}</span>
    </Link>
  );
}

export default function Shopping() {
  const { api, run, busy, message } = useTask();
  const [menu, setMenu] = useState<MerchantOffer[]>([]);
  const [best, setBest] = useState<Basket>();
  const [matches, setMatches] = useState(0);
  const [suggestions, setSuggestions] = useState<{ title: string; offers: MerchantOffer[] }[]>([]);
  const partner = usePartnerCart();
  const { cart } = useShop();
  async function catalogue() {
    const items: MerchantOffer[] = [];
    for (let page = 1; page <= 10; page++) {
      const offers = await api.merchantOffers(undefined, page);
      items.push(...offers);
      if (offers.length < 24) break;
    }
    return items;
  }
  async function compare(terms: string, point: number) {
    setBest(undefined);
    const options = baskets(terms, await catalogue());
    const deliveryLatitude = PLACES[point].lat,
      deliveryLongitude = PLACES[point].lng;
    const results: Basket[] = [];
    for (const offers of options) {
      const stores: MultiCheckout["stores"] = [];
      for (const o of offers) {
        let store = stores.find((x) => x.merchantId === o.merchant.id);
        if (!store) {
          store = { merchantId: o.merchant.id, items: [] };
          stores.push(store);
        }
        store.items.push({ listingId: o.id, quantity: 1 });
      }
      try {
        if (stores.length === 1) {
          const q = await api.quoteOrder({ ...stores[0], deliveryLatitude, deliveryLongitude, bestCode: true });
          results.push({
            offers,
            total: q.total,
            delivery: q.deliveryFee,
            discount: q.discount + q.codeDiscount,
            code: q.promoCode,
          });
        } else {
          const q = await api.quoteMulti(
            { stores, deliveryLatitude, deliveryLongitude },
            new AbortController().signal,
          );
          results.push({
            offers,
            total: q.reduce((n, x) => n + x.total, 0),
            delivery: q.reduce((n, x) => n + x.deliveryFee, 0),
            discount: q.reduce((n, x) => n + (x.discount ?? 0), 0),
          });
        }
      } catch (e) {
        if (!(e instanceof ApiError) || ![400, 404, 409].includes(e.status)) throw e;
      }
    }
    if (!results.length) throw Error("No eligible baskets. Try another product or store.");
    setMatches(results.length);
    setBest(results.sort((a, b) => a.total - b.total)[0]);
  }
  return (
    <div className="space-y-5">
      <p>
        Uses standard items from up to 240 recent partner listings. Prices and stock are checked again at checkout.
      </p>
      {message}
      <div className={grid}>
        <Card title="Seven-day meal planner">
          <p className="text-sm text-muted">
            Suggestions learn from recent delivered orders and rotate dishes within your food budget. Preferences
            match menu text only. Check ingredients with the store.
          </p>
          <form
            className="space-y-3"
            onChange={() => setMenu([])}
            onSubmit={(e) => {
              e.preventDefault();
              const form = new FormData(e.currentTarget);
              void run(async () => {
                const [options, orders] = await Promise.all([catalogue(), api.myOrders()]);
                const history = orders
                  .filter((x) => x.status === "Delivered" && x.refundStatus !== "Approved")
                  .flatMap((x) => x.items.map((i) => i.listingId));
                const meals = week(
                  options,
                  history,
                  Number(form.get("budget")),
                  String(form.get("preference")),
                  String(form.get("avoid")),
                );
                if (!meals.length)
                  throw Error("No seven meals fit. Raise the budget or broaden your menu preferences.");
                setMenu(meals);
              });
            }}
          >
            <label className="label">
              Weekly budget · USD before delivery
              <input name="budget" className="input" type="number" min="1" step=".01" required defaultValue={35} />
            </label>
            <label className="label">
              Required keyword
              <input name="preference" className="input" placeholder="e.g. vegetarian" />
            </label>
            <label className="label">
              Exclude words
              <input name="avoid" className="input" placeholder="e.g. beef, pork" />
            </label>
            <button className="btn-primary" disabled={busy}>
              Plan my week
            </button>
          </form>
          {menu.map((o, i) => (
            <div key={i} className="flex gap-4">
              <span>Day {i + 1}</span>
              <Product offer={o} />
            </div>
          ))}
          {!!menu.length && (
            <strong className="block">Weekly food cost · {usd(menu.reduce((n, x) => n + x.price, 0))}</strong>
          )}
        </Card>
        <Card title="Compare delivered baskets">
          <p className="text-sm text-muted">
            Search for up to three items. Compare the three cheapest matches per item, including delivery,
            first-order offers and eligible promotions.
          </p>
          <form
            className="space-y-3"
            onChange={() => setBest(undefined)}
            onSubmit={(e) => {
              e.preventDefault();
              const form = new FormData(e.currentTarget);
              void run(() => compare(String(form.get("items")), Number(form.get("point"))));
            }}
          >
            <label className="label">
              Items
              <input className="input" name="items" placeholder="rice, tea" required />
            </label>
            <label className="label">
              Delivery landmark
              <select name="point" className="input">
                {PLACES.map((p, i) => (
                  <option key={i} value={i}>
                    {p.name}
                  </option>
                ))}
              </select>
            </label>
            <button className="btn-primary" disabled={busy}>
              {busy ? "Checking…" : "Find lowest total"}
            </button>
          </form>
          {best && (
            <>
              <p className="font-bold">
                Best of {matches} quotes · {usd(best.total)}
              </p>
              {best.offers.map((o, i) => (
                <Product offer={o} key={i} />
              ))}
              <p>
                Delivery {usd(best.delivery)} · Savings {usd(best.discount)}
              </p>
              {best.code && <p>Apply {best.code} or select best coupon at checkout.</p>}
              {partner.lines.length || cart.lines.length ? (
                <p>Finish the current cart before adding this basket.</p>
              ) : (
                <button
                  className="btn-outline"
                  disabled={busy}
                  onClick={() =>
                    run(async () => {
                      for (const o of best.offers) {
                        if (addPartnerItem(o, () => false, 1, true) !== "ok")
                          throw Error("The cart changed. Review items before checkout.");
                        void api.post("plus/events", { listingId: o.id, added: true }).catch(() => {});
                      }
                      return "Basket added. Choose the same landmark at checkout.";
                    })
                  }
                >
                  Add basket
                </button>
              )}
              <Link href="/cart" className="block font-bold text-brand">
                Open cart →
              </Link>
            </>
          )}
        </Card>
      </div>
      <div id="replacements" className="scroll-mt-24">
        <Card title="Find replacements">
          <p>
            Compare alternatives for unavailable products from recent rejected orders and sold-out items. Choose a
            replacement to review its current options.
          </p>
          <button
            className="btn-outline"
            disabled={busy}
            onClick={() =>
              run(async () => {
                const [offers, orders] = await Promise.all([catalogue(), api.myOrders()]);
                const unavailable = orders
                  .filter((o) => o.status === "Rejected")
                  .flatMap((o) => o.items.map((i) => ({ id: i.listingId, title: i.title, price: i.unitPrice })));
                const missing = [...unavailable, ...offers.filter((o) => o.stock === 0)].slice(0, 10);
                setSuggestions(
                  missing.map((o) => {
                    const reference = offers.find((x) => x.id === o.id);
                    const similar = offers.filter(
                      (x) => !reference || x.merchant.service === reference.merchant.service,
                    );
                    return {
                      title: o.title,
                      offers: alternatives(o.title, o.price, similar, o.id, reference?.categoryId),
                    };
                  }),
                );
                if (!missing.length) return "No unavailable items found.";
              })
            }
          >
            Check alternatives
          </button>
          {suggestions.map((s, i) => (
            <div key={i} className="space-y-2 border-t border-border pt-3">
              <strong>{s.title}</strong>
              {!s.offers.length && <p>No available replacement found.</p>}
              {s.offers.map((o) => (
                <Product key={o.id} offer={o} />
              ))}
            </div>
          ))}
        </Card>
      </div>
    </div>
  );
}
