"use client";

import { FoodProgress } from "./FoodProgress";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import type { MerchantOrder, MerchantOrderStatus } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { addPartnerItem } from "@/lib/cart";
import { useT, type MessageKey } from "@/lib/i18n";
import { merchantProductTitle } from "@/lib/merchant-content";
import { toast } from "@/lib/toast";
import { formatPaid } from "@/lib/currency";
import { askReplaceCart, confirmDialog, withReplaceConfirm } from "@/lib/dialog";

const STEPS: { status: MerchantOrderStatus; label: MessageKey }[] = [
  { status: "Pending", label: "orders.stepPlaced" },
  { status: "Accepted", label: "orders.stepAccepted" },
  { status: "OnTheWay", label: "orders.stepOnTheWay" },
  { status: "Delivered", label: "orders.stepDelivered" },
];
const ENDED: MerchantOrderStatus[] = ["Rejected", "Cancelled"];

import { CustomerOrderTools } from "./OrderTools";

export function PartnerOrderList({ orders, error, placed, onChanged, onCancel }: {
  orders: MerchantOrder[]; error: boolean; placed: string | null; onChanged: (order: MerchantOrder) => void;
  onCancel?: (id: string) => Promise<MerchantOrder>;
}) {
  const { api, user } = useAuth();
  const { t, lang, dateLocale, pick } = useT();
  const router = useRouter();
  const [busy, setBusy] = useState<string | null>(null);
  const placedOrder = placed ? orders.find((o) => o.id === placed) : undefined;

  async function cancel(order: MerchantOrder) {
    if (!(await confirmDialog({ title: t("orders.cancelConfirm"), confirmLabel: t("dialog.cancelOrder"), cancelLabel: t("dialog.keep"), tone: "danger" }))) return;
    setBusy(order.id);
    try { onChanged(await (onCancel ? onCancel(order.id) : api.cancelOrder(order.id))); toast(t("orders.cancelled")); }
    catch (err) { toast(errorMessage(err, t), "error"); }
    finally { setBusy(null); }
  }

  async function orderAgain(order: MerchantOrder) {
    const ask = askReplaceCart(t);
    for (const [index, item] of order.items.entries()) {
      const offer = { id: (item.choiceId ? item.listingId+":"+item.choiceId : item.listingId) + (item.addOns ?? []).map(a => "+" + a.id).sort().join(""), title: item.title, price: item.unitPrice, imageUrl: "", merchant: { id: order.merchantId, businessName: order.merchantName } };
      const result = await withReplaceConfirm((confirmReplace) => addPartnerItem(offer, confirmReplace, item.quantity, user?.role === "Customer"), ask);
      if (result === "declined" && index === 0) return;
      if (result === "limit") { toast(t("partner.limit"), "error"); break; }
    }
    // The cart page reloads the store's live prices and drops anything no longer sold.
    toast(t("orders.reordered"));
    router.push("/cart");
  }

  if (!orders.length && !error) return null;
  return (
    <section className="mt-6" aria-labelledby="partner-orders-title">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="partner-orders-title" className="text-xl font-bold">{t("orders.partnerTitle")}</h2>
        <p className="text-xs text-muted">{t("orders.live")}</p>
      </div>
      {error && <p role="status" className="mt-3 text-sm text-muted">{t("orders.loadError")}</p>}
      {placedOrder && <p className="mt-3 rounded-xl bg-brand-soft p-4 font-medium text-brand">{placedOrder.checkoutId
        ? pick("Your payment went through. Track each store’s delivery separately below.", "ការទូទាត់បានជោគជ័យ។ តាមដានការដឹករបស់ហាងនីមួយៗខាងក្រោម។")
        : t("orders.partnerPlaced", { store: placedOrder.merchantName })}</p>}
      <div className="mt-3 space-y-4">
        {orders.map((o) => {
          const step = STEPS.findIndex((s) => s.status === o.status);
          const ended = ENDED.includes(o.status);
          return (
            <article key={o.id} className="card p-5">
              <div className="flex flex-wrap items-start justify-between gap-2">
                <div className="min-w-0">
                  <Link href={`/partners/${o.merchantId}`} className="font-semibold hover:text-brand">{o.merchantName}</Link>
                  {o.checkoutId && <p className="text-xs font-semibold text-brand">{pick("Multi-store payment", "ការទូទាត់ច្រើនហាង")} · #{o.checkoutId.slice(0, 8)}</p>}
                  {o.scheduledFor && <p className="font-semibold text-brand">{pick("Scheduled","បានកំណត់ពេល")} · {new Date(o.scheduledFor).toLocaleString(dateLocale,{ timeZone:"Asia/Phnom_Penh" })}</p>}
                  <p className="text-sm text-muted">#{o.id.slice(0, 8).toUpperCase()} · {new Date(o.createdAt).toLocaleString(dateLocale)}</p>
                </div>
                <p className="text-right font-bold">{formatPaid(o.total, o.currency, o.exchangeRate)}{o.currency === "KHR" && <span className="block text-xs font-normal text-muted">{t("currency.approx", { amount: money(o.total) })}</span>}</p>
              </div>
              {!ended && (
                <ol className="mt-4 grid grid-cols-4 gap-2 text-xs">
                  {STEPS.map((s, i) => (
                    <li key={s.status}>
                      <div className={`h-1.5 rounded-full ${i <= step ? "bg-brand" : "bg-border"}`} />
                      <p className={`mt-1 ${i <= step ? "font-semibold text-brand" : "text-muted"}`}>{t(s.label)}</p>
                    </li>
                  ))}
                </ol>
              )}
              {!o.expired && !(o.status === "Accepted" && o.estimatedReadyAt) &&
                <p className={`mt-2 text-sm ${ended ? "font-medium text-red-600 dark:text-red-400" : ""}`} aria-live="polite">{t(`orders.status.${o.status}`)}</p>}
              <FoodProgress order={o} />
              <dl className="mt-3 space-y-1 border-t border-border pt-3 text-sm">
                {o.items.map((i) => (
                  <div key={(i.choiceId ?? i.listingId) + (i.addOns ?? []).map(a => a.id).join("+")} className="flex justify-between gap-4"><dt>{i.quantity} × {merchantProductTitle(i.title, lang, o.service)}</dt><dd className="shrink-0">{money(i.lineTotal)}</dd></div>
                ))}
                {!!o.discount && <div className="flex justify-between gap-4 text-brand"><dt>{t("cart.promo", { promo: "" })}</dt><dd>−{money(o.discount)}</dd></div>}
                {!!o.codeDiscount && <div className="flex justify-between gap-4 text-brand"><dt>{t("cart.promo", { promo: o.promoCode ?? "" })}</dt><dd>−{money(o.codeDiscount)}</dd></div>}
                <div className="flex justify-between gap-4 text-muted"><dt>{t("cart.deliveryFee")}</dt><dd>{money(o.deliveryFee)}</dd></div>
              </dl>
              <CustomerOrderTools order={o} guest={!!onCancel} />
              {o.note && <p className="mt-2 text-sm text-muted">📝 {o.note}</p>}
              <p className="mt-2 text-sm text-muted">📍 {o.deliveryAddress} · {t(o.paymentMethod === "Wallet" ? "wallet.name" : o.paymentMethod === "Card" ? "cart.card" : "cart.cash")} · {o.currency ?? "USD"}</p>
              <div className="mt-4 flex flex-wrap gap-2">
                {!onCancel && !ended && o.status !== "Delivered" && <Link className="btn-outline h-9 text-sm" href={"/messages#"+o.id}>{pick("Order chat","សារបញ្ជាទិញ")}</Link>}
                {o.status === "Pending" && (
                  <button type="button" onClick={() => void cancel(o)} disabled={busy === o.id} className="btn-outline h-9 text-sm hover:text-red-600">{t("orders.cancel")}</button>
                )}
                {(o.status === "Delivered" || ended) && (
                  <button type="button" onClick={() => orderAgain(o)} className="btn-primary h-9 text-sm">↻ {t("orders.orderAgain")}</button>
                )}
              </div>
            </article>
          );
        })}
      </div>
    </section>
  );
}
