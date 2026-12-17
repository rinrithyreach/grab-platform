import type { MerchantOffer } from "./api";

const available = (o: MerchantOffer) => o.stock !== 0 && o.merchant.isOpen !== false;
const words = (text: string) => new Set(text.toLowerCase().match(/[\p{L}\p{N}]+/gu) ?? []);
const cents = (n: number) => Math.round(n * 100);

export function alternatives(
  title: string,
  price: number,
  offers: MerchantOffer[],
  exclude?: string,
  category?: string | null,
) {
  const wanted = words(title);
  function score(o: MerchantOffer) {
    const common = [...words(o.title)].filter((w) => wanted.has(w)).length;
    return (
      common * 3 + (category && category === o.categoryId ? 2 : 0) - Math.abs(price - o.price) / Math.max(price, 1)
    );
  }
  return offers
    .filter((o) => available(o) && o.id !== exclude)
    .sort((a, b) => score(b) - score(a))
    .slice(0, 3);
}

// Nearest-neighbour recommendations from delivered dishes, with repeat penalties and a hard weekly price limit.
export function week(
  offers: MerchantOffer[],
  history: string[],
  budget: number,
  preference: string,
  avoid: string,
) {
  const limit = cents(budget);
  const exclude = avoid
    .toLowerCase()
    .split(",")
    .map((x) => x.trim())
    .filter(Boolean);
  const eligible = offers.filter((o) => {
    const description = (o.title + " " + o.description).toLowerCase();
    return (
      available(o) &&
      o.merchant.service === "GrabFood" &&
      description.includes(preference.toLowerCase().trim()) &&
      !exclude.some((word) => description.includes(word))
    );
  });
  const liked = history
    .flatMap((id) => offers.filter((x) => x.id === id))
    .map((o) => words(o.title + " " + o.description));
  const ranked = eligible.map((offer) => {
    const tokens = words(offer.title + " " + offer.description);
    const similarity = liked
      .map((p) => [...p].filter((w) => tokens.has(w)).length / Math.sqrt(Math.max(1, p.size * tokens.size)))
      .sort((a, b) => b - a)
      .slice(0, 3)
      .reduce((a, b) => a + b, 0);
    return { offer, similarity };
  });
  let remaining = limit;
  const chosen: MerchantOffer[] = [];
  for (let i = 0; i < 7; i++) {
    const active = ranked.filter(({ offer: o }) => (o.stock ?? 7) > chosen.filter((x) => x.id === o.id).length);
    const weight = ({ offer: o, similarity }: (typeof ranked)[number]) =>
      similarity - 3 * chosen.filter((x) => x.id === o.id).length - (chosen.at(-1)?.id === o.id ? 3 : 0);
    const next = active
      .sort((a, b) => weight(b) - weight(a) || a.offer.price - b.offer.price)
      .find(({ offer: o }) => {
        const cheapest = active
          .flatMap(({ offer: item }) => {
            const used = chosen.filter((x) => x.id === item.id).length + Number(o.id === item.id);
            return Array<number>(Math.max(0, Math.min(7, (item.stock ?? 7) - used))).fill(cents(item.price));
          })
          .sort((a, b) => a - b)
          .slice(0, 6 - i);
        return cheapest.length === 6 - i && cents(o.price) + cheapest.reduce((a, b) => a + b, 0) <= remaining;
      });
    if (!next) return [];
    chosen.push(next.offer);
    remaining -= cents(next.offer.price);
  }
  return chosen;
}

export function baskets(text: string, offers: MerchantOffer[]) {
  const terms = text
    .split(",")
    .map((t) => t.toLowerCase().trim())
    .filter(Boolean);
  if (terms.length < 1 || terms.length > 3) throw Error("Choose one to three comma-separated items.");
  let candidates: MerchantOffer[][] = [[]];
  for (const term of terms) {
    const options = offers
      .filter((o) => available(o) && o.title.toLowerCase().includes(term))
      .sort((a, b) => a.price - b.price)
      .slice(0, 3);
    if (!options.length) throw Error("No available matches for " + term);
    candidates = candidates.flatMap((list) =>
      options.filter((o) => list.filter((x) => x.id === o.id).length < (o.stock ?? 50)).map((o) => [...list, o]),
    );
  }
  // Only the first store qualifies for a first-order deal. Compare all possible first stores.
  return candidates.flatMap((list) =>
    [...new Set(list.map((o) => o.merchant.id))].map((first) =>
      [...list].sort((a, b) => Number(b.merchant.id === first) - Number(a.merchant.id === first)),
    ),
  );
}
