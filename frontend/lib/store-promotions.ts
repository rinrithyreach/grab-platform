import type { StorePromotion } from "./api";

type Choose = (en: string, km: string) => string;

/** One line for a store-wide deal on a store card, e.g. "20% off your first order". */
export function storePromotionLabel(p: StorePromotion, pick: Choose, money: (n: number) => string) {
  const first = p.firstOrderOnly ? pick(" your first order", " លើការបញ្ជាទិញដំបូង") : "";
  const base = p.kind === "percent" ? pick(`${p.value}% off`, `បញ្ចុះ ${p.value}%`) + first
    : p.kind === "amount" ? pick(`${money(p.value)} off`, `បញ្ចុះ ${money(p.value)}`) + first
    : p.kind === "freeDelivery" ? pick("Free delivery", "ដឹកជូនឥតគិតថ្លៃ") + first
    : pick(`Buy ${p.buyQuantity}, get ${p.freeQuantity} free`, `ទិញ ${p.buyQuantity} ថែម ${p.freeQuantity}`) + first;
  return p.minSubtotal > 0 ? `${base} · ${pick(`over ${money(p.minSubtotal)}`, `ពេលទិញលើស ${money(p.minSubtotal)}`)}` : base;
}

/** The ?category= link from the home page uses the English names; match them case-insensitively. */
export function matchCategory(categories: string[], wanted: string | undefined) {
  if (!wanted) return "All";
  return categories.find((c) => c.toLowerCase() === wanted.toLowerCase()) ?? "All";
}
