"use client";

/**
 * Cart for products published by merchant partners (/partners/[id]).
 * Signed-in carts sync through account data. The order API re-prices
 * every line from the database at checkout. Titles/prices here are only for display.
 *
 * Single-store snapshots keep their original shape. Mixed carts carry a merchant per line.
 */
import { useSyncExternalStore } from "react";
import { DELIVERY_FEE } from "./brand";
import { createLocalStore } from "./local-store";

export const MAX_PARTNER_QTY = 50;
export const MAX_PARTNER_LINES = 30;

export interface PartnerLine { merchantId?: string; merchantName?: string; listingId: string; title: string; price: number; imageUrl: string; qty: number; stock?: number | null }
export interface PartnerCart { merchantId: string | null; merchantName: string; lines: PartnerLine[] }
/** The fields of a storefront listing the cart needs. */
export interface PartnerOffer { addOns?: { id: string; name: string; price: number; group?: string | null }[]; choices?: { id:string; name:string; price:number; stock:number }[]; id: string; title: string; price: number; imageUrl: string; stock?: number | null; merchant: { id: string; businessName: string } }

const EMPTY: PartnerCart = { merchantId: null, merchantName: "", lines: [] };
const validLine = (l: PartnerLine) => !!l && typeof l.listingId === "string" && typeof l.title === "string"
  && (l.merchantId === undefined || (typeof l.merchantId === "string" && typeof l.merchantName === "string"))
  && typeof l.imageUrl === "string" && Number.isFinite(l.price) && l.price > 0
  && Number.isSafeInteger(l.qty) && l.qty > 0 && l.qty <= MAX_PARTNER_QTY;
const store = createLocalStore<PartnerCart>("grab-partner-cart-v1", EMPTY, (value): value is PartnerCart => {
  const c = value as PartnerCart;
  return !!c && (c.merchantId === null || typeof c.merchantId === "string") && typeof c.merchantName === "string"
    && Array.isArray(c.lines) && c.lines.length <= MAX_PARTNER_LINES && c.lines.every(validLine);
});

export const usePartnerCart = () => useSyncExternalStore(store.subscribe, store.get, store.getInitial);
export const partnerCart = () => store.get();

const round = (n: number) => Math.round(n * 100) / 100;

export function partnerGroups(cart: PartnerCart) {
  const groups = new Map<string, { merchantId: string; merchantName: string; lines: PartnerLine[] }>();
  for (const line of cart.lines) {
    const id = line.merchantId ?? cart.merchantId;
    if (!id) continue;
    const group = groups.get(id) ?? { merchantId: id, merchantName: line.merchantName ?? cart.merchantName, lines: [] };
    group.lines.push(line);
    groups.set(id, group);
  }
  return [...groups.values()];
}

function regroup(cart: PartnerCart): PartnerCart {
  const groups = partnerGroups(cart);
  if (!groups.length) return EMPTY;
  if (groups.length === 1) return { ...groups[0], lines: cart.lines.map(line => {
    const value = { ...line };
    delete value.merchantId;
    delete value.merchantName;
    return value;
  }) };
  return { merchantId: groups[0].merchantId, merchantName: groups.map(g => g.merchantName).join(" · "), lines: cart.lines };
}

/** Item count and money totals. Checkout replaces the default fee with the server quote for the selected point. */
export function partnerTotals(cart: PartnerCart) {
  const count = cart.lines.reduce((n, l) => n + l.qty, 0);
  const subtotal = round(cart.lines.reduce((sum, l) => sum + l.price * l.qty, 0));
  const deliveryFee = partnerGroups(cart).length * DELIVERY_FEE;
  return { count, subtotal, deliveryFee, total: round(subtotal + deliveryFee) };
}

/** Preserve the existing listing:variant keys. Only customized lines have a + suffix. */
export function partnerOrderItem(line: PartnerLine) {
  const [product, ...addOnIds] = line.listingId.split("+");
  const [listingId, choiceId] = product.split(":");
  return { listingId, quantity: line.qty, ...(choiceId && { choiceId }), ...(addOnIds.length && { addOnIds }) };
}

function reserved(cart: PartnerCart, key: string) {
  const product = key.split("+")[0];
  return cart.lines.reduce((total, line) => total + (line.listingId.split("+")[0] === product ? line.qty : 0), 0);
}

/** Signed-in customers can combine up to four stores. */
export function putPartnerItem(offer: PartnerOffer, qty = 1, multi = false) {
  if (!Number.isSafeInteger(qty) || qty <= 0 || !Number.isFinite(offer.price) || !(offer.price > 0)) return false;
  const current = store.get();
  const cart = multi || current.merchantId === offer.merchant.id ? current : EMPTY;
  const groups = partnerGroups(cart);
  const addingStore = !groups.some(g => g.merchantId === offer.merchant.id);
  if (addingStore && groups.length >= 4) return false;
  const mixed = groups.length > 1 || (groups.length === 1 && addingStore);
  const existing = cart.lines.find((l) => l.listingId === offer.id);
  if (reserved(cart, offer.id) + qty > Math.min(offer.stock ?? MAX_PARTNER_QTY, MAX_PARTNER_QTY) || (!existing && cart.lines.length >= MAX_PARTNER_LINES)) return false;
  const line = { listingId: offer.id, title: offer.title, price: offer.price, imageUrl: offer.imageUrl, stock: offer.stock,
    ...(mixed && { merchantId: offer.merchant.id, merchantName: offer.merchant.businessName }) };
  const lines = existing
    ? cart.lines.map((l) => (l.listingId === offer.id ? { ...l, ...line, qty: l.qty + qty } : l))
    : [...cart.lines, { ...line, qty }];
  store.set(mixed ? regroup({ ...cart, lines: lines.map(l => l.merchantId ? l :
    { ...l, merchantId: cart.merchantId!, merchantName: cart.merchantName }) }) :
    { merchantId: offer.merchant.id, merchantName: offer.merchant.businessName, lines });
  return true;
}

/** Changes one line's quantity; 0 removes it. */
export function setPartnerQty(listingId: string, qty: number) {
  if (!Number.isSafeInteger(qty) || qty < 0 || qty > MAX_PARTNER_QTY) return;
  const cart = store.get();
  const current = cart.lines.find(l => l.listingId === listingId);
  if (current && qty > current.qty && reserved(cart, listingId) + qty - current.qty > Math.min(current.stock ?? MAX_PARTNER_QTY, MAX_PARTNER_QTY)) return;
  const lines = cart.lines.map((l) => (l.listingId === listingId ? { ...l, qty } : l)).filter((l) => l.qty > 0);
  store.set(regroup({ ...cart, lines }));
}

export function clearPartnerCart() {
  if (store.get().lines.length || store.get().merchantId) store.set(EMPTY);
}

/** A completed request must not erase a cart edited while it was in flight. */
export function clearSubmittedPartnerCart(submitted: PartnerCart) {
  if (store.get() === submitted) clearPartnerCart();
}

/**
 * Brings the cart up to date with the merchant's current storefront: new titles/prices
 * are shown and products that were unpublished are removed. Returns how many lines were removed.
 */
export function refreshPartnerCart(merchantId: string, merchantName: string, listings: Omit<PartnerOffer, "merchant">[]) {
  const cart = store.get();
  if (cart.merchantId !== merchantId || !cart.lines.length || partnerGroups(cart).length > 1) return 0;
  const byId = new Map(listings.map((l) => [l.id, l]));
  for (const item of listings) for (const option of item.choices ?? []) {
    const id = item.id + ":" + option.id;
    byId.set(id,{...item, id, title:item.title+" · "+option.name, price:option.price, stock:option.stock});
  }
  const lines = cart.lines.flatMap((l) => {
    const [sku, ...ids] = l.listingId.split("+");
    const live = byId.get(sku);
    if (!live || live.stock === 0) return [];
    const extras = (live.addOns ?? []).filter(a => ids.includes(a.id));
    const groups = extras.flatMap(a => a.group ? [a.group.toLowerCase()] : []);
    if (extras.length !== ids.length || new Set(groups).size !== groups.length) return [];
    const title = live.title + (extras.length ? " · " + extras.map(a => a.name).join(", ") : "");
    const price = round(extras.reduce((sum, a) => sum + a.price, live.price));
    return [{ ...l, title, price, imageUrl: live.imageUrl, stock: live.stock }];
  });
  const removed = cart.lines.length - lines.length;
  const next = lines.length ? { merchantId, merchantName, lines } : EMPTY;
  if (JSON.stringify(next) !== JSON.stringify(cart)) store.set(next);
  return removed;
}
