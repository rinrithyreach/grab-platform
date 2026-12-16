"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { money } from "@/lib/brand";
import { getItem } from "@/lib/catalog";
import {
  applyPromoCode, cartDetails, clearCart, isValidAddress, placeOrder, removePromoCode, setQty, setTip, useShop,
  TIP_OPTIONS, type PaymentMethod,
} from "@/lib/cart";
import { useT, type MessageKey } from "@/lib/i18n";
import { useNow } from "@/lib/clock";
import { formatTime, isOpenAt } from "@/lib/hours";
import { canPayWithWallet, chosenOptions } from "@/lib/pricing";
import { toast } from "@/lib/toast";
import MultiCheckout from "@/components/MultiCheckout";
import { partnerGroups, usePartnerCart } from "@/lib/partner-cart";
import { useWallet } from "@/lib/wallet";
import { useAuth } from "@/lib/auth";
import BackButton from "@/components/BackButton";
import PartnerCheckout from "@/components/PartnerCheckout";
import DeliveryAddressField from "@/components/DeliveryAddressField";
import CardPaymentFields from "@/components/CardPaymentFields";
import CurrencyPicker from "@/components/CurrencyPicker";
import { formatPaid, type Currency } from "@/lib/currency";
import { CARD_FIELDS, EMPTY_CARD, validateCard } from "@/lib/card";
import { normalizePhoneNumber } from "@/lib/phone";

const PAYMENTS: { value: PaymentMethod; icon: string; label: MessageKey }[] = [
  { value: "Cash", icon: "💵", label: "cart.cash" },
  { value: "Card", icon: "💳", label: "cart.card" },
  { value: "Wallet", icon: "👛", label: "wallet.name" },
];

export default function CartPage() {
  const router = useRouter();
  const { t, pick, dateLocale } = useT();
  const { cart, orders } = useShop();
  const { user } = useAuth();
  const userId = user?.id ?? null;
  const { balance, hasWallet } = useWallet(userId);
  const {
    store, lines, subtotal, discount, normalFee, deliveryFee, total, deal, amountToUnlock,
    promoCode, codeDiscount, codeValid, codeError: currentCodeError, tip, promotionLabel,
  } = cartDetails(cart, orders);
  const now = useNow();
  // The clock is 0 until the page is in the browser; treat the store as open until then.
  const storeClosed = !!store && now > 0 && !isOpenAt(store.hours, new Date(now));
  const walletShort = !canPayWithWallet(balance, total);
  const promoLabel = promotionLabel;
  // For "buy X get Y": how many more of one item until the next free one.
  // Counted per dish across option lines, the same way lib/pricing.ts applies the deal.
  const perDish = new Map<string, number>();
  for (const l of lines) perDish.set(l.itemId, (perDish.get(l.itemId) ?? 0) + l.qty);
  const buyGetGap = deal?.type === "buyGetFree" && !discount && perDish.size
    ? Math.min(...[...perDish.values()].map((qty) => deal.buy + deal.free - (qty % (deal.buy + deal.free))))
    : 0;
  const [address, setAddress] = useState("");
  const [payment, setPayment] = useState<PaymentMethod>("Cash");
  // Guests have no wallet; if Wallet was picked before logging out, fall back to Cash.
  const method: PaymentMethod = payment === "Wallet" && !hasWallet ? "Cash" : payment;
  const [chosenCurrency, setCurrency] = useState<Currency>("USD");
  // The wallet holds US dollars, so a wallet payment is always in USD.
  const currency: Currency = method === "Wallet" ? "USD" : chosenCurrency;
  const [note, setNote] = useState("");
  // Card details live only in this component state; they are never saved with the order.
  const [card, setCard] = useState(EMPTY_CARD);
  const [cardChecked, setCardChecked] = useState(false);
  const [addressError, setAddressError] = useState(false);
  // Starts as the signed-in account's number until the customer types another one.
  const [phoneInput, setPhoneInput] = useState<string | null>(null);
  const contactPhone = phoneInput ?? user?.phoneNumber ?? "";
  const [phoneChecked, setPhoneChecked] = useState(false);
  const phoneInvalid = !normalizePhoneNumber(contactPhone);
  const [detectingAddress, setDetectingAddress] = useState(false);
  const [codeInput, setCodeInput] = useState("");
  const [codeError, setCodeError] = useState("");
  const partner = usePartnerCart();

  // Products from a merchant partner have their own checkout (saved by the API).
  if (partner.lines.length && !lines.length) return partnerGroups(partner).length > 1
    ? <MultiCheckout cart={partner} key={user?.id} /> : <PartnerCheckout />;

  if (!store || store.kind !== "food" || !lines.length) {
    return (
      <div className="mx-auto max-w-xl px-4 py-8 text-center">
        <div className="text-left"><BackButton href="/" /></div>
        <p className="mt-10 text-6xl" aria-hidden>🛒</p>
        <h1 className="mt-4 text-2xl font-bold">{t("cart.emptyTitle")}</h1>
        <p className="mt-2 text-muted">{t("cart.emptyText")}</p>
        <div className="mt-6 flex flex-wrap justify-center gap-3">
          <Link href="/food" className="btn-primary">{t("cart.browseFood")}</Link>
          <Link href="/express" className="btn-outline">{t("cart.browseExpress")}</Link>
        </div>
        {cart.lines.length > 0 && <button onClick={clearCart} className="mt-4 text-sm text-muted underline">{t("cart.clear")}</button>}
      </div>
    );
  }


  function applyCode(e: React.FormEvent) {
    e.preventDefault();
    if (!codeInput.trim()) return;
    const result = applyPromoCode(codeInput);
    if (result === "ok") { setCodeError(""); setCodeInput(""); toast(t("cart.codeApplied")); }
    else setCodeError(t(result === "minSpend" ? "cart.codeMinSpend" : "cart.codeInvalid"));
  }

  function checkout(e: React.FormEvent) {
    e.preventDefault();
    if (storeClosed || detectingAddress) return;
    if (phoneInvalid) {
      setPhoneChecked(true);
      document.getElementById("contact-phone")?.focus();
      return;
    }
    if (!isValidAddress(address)) {
      setAddressError(true);
      document.getElementById("address")?.focus();
      return;
    }
    if (method === "Card") {
      const cardErrors = validateCard(card);
      const first = CARD_FIELDS.find((f) => cardErrors[f]);
      if (first) { setCardChecked(true); document.getElementById(`card-${first}`)?.focus(); return; }
    }
    const result = placeOrder(address.trim(), method, note.trim(), userId, currency, contactPhone);
    if ("error" in result) {
      if (result.error === "phone") { setPhoneChecked(true); document.getElementById("contact-phone")?.focus(); }
      if (result.error === "insufficient") toast(t("wallet.insufficient", { balance: money(balance) }), "error");
      if (result.error === "loginRequired") toast(t("wallet.loginToUse"), "error");
      return;
    }
    router.push(`/orders?placed=${result.order.id}`);
  }

  return (
    <div className="mx-auto grid max-w-5xl gap-6 px-4 py-8 lg:grid-cols-[1fr_380px]">
      <section className="min-w-0">
        <BackButton href={`/store/${store.id}`} />
        <div className="flex items-end justify-between gap-4">
          <div className="min-w-0">
            <h1 className="text-3xl font-bold">{t("cart.title")}</h1>
            <p className="mt-1 truncate text-muted">{t("cart.from")} <Link href={`/store/${store.id}`} className="font-medium text-brand">{store.name}</Link></p>
          </div>
          <button onClick={clearCart} className="shrink-0 text-sm text-muted hover:text-red-600">{t("cart.clear")}</button>
        </div>

        <ul className="card mt-4 divide-y divide-border">
          {lines.map((l) => {
            const item = getItem(store.id, l.itemId);
            const optionText = item ? chosenOptions(item, l.optionIds).map((o) => pick(o.choice.name, o.choice.km)).join(" · ") : "";
            return (
            <li key={l.key} className="flex items-center gap-3 p-4">
              <div className="min-w-0 flex-1">
                <p className="font-medium">{pick(l.name, item?.km?.name)}</p>
                {optionText && <p className="text-sm text-muted">{optionText}</p>}
                <p className="text-sm text-muted">{t("cart.each", { price: money(l.price) })}</p>
              </div>
              <div className="flex shrink-0 items-center gap-2">
                <button onClick={() => setQty(l.key, l.qty - 1)} aria-label={t("store.decrease")} className="grid h-8 w-8 place-items-center rounded-full border border-border font-bold hover:bg-brand-soft">−</button>
                <span className="w-5 text-center font-semibold">{l.qty}</span>
                <button onClick={() => setQty(l.key, l.qty + 1)} aria-label={t("store.increase")} className="grid h-8 w-8 place-items-center rounded-full border border-border font-bold hover:bg-brand-soft">+</button>
              </div>
              <p className="w-14 shrink-0 text-right font-semibold">{money(l.price * l.qty)}</p>
            </li>
            );
          })}
        </ul>

        {/* Promo code */}
        <div className="card mt-4 p-4">
          {promoCode ? (
            <div className="flex items-center justify-between gap-3">
              <p className="text-sm">
                🏷️ <span className="font-semibold">{promoCode}</span>{" "}
                <span className={codeValid ? "text-brand" : "text-muted"}>{codeValid ? t("cart.codeActive") : t(currentCodeError === "minSpend" ? "cart.codeMinSpend" : "cart.codeInvalid")}</span>
              </p>
              <button onClick={removePromoCode} className="shrink-0 text-sm text-muted hover:text-red-600">{t("cart.codeRemove")}</button>
            </div>
          ) : (
            <form onSubmit={applyCode}>
              <label className="label" htmlFor="promo">{t("cart.codeLabel")}</label>
              <div className="flex gap-2">
                <input
                  id="promo" className="input uppercase" value={codeInput} autoComplete="off"
                  onChange={(e) => { setCodeInput(e.target.value); setCodeError(""); }}
                  placeholder="GROUP6" aria-invalid={!!codeError} aria-describedby={codeError ? "promo-error" : undefined}
                />
                <button className="btn-outline shrink-0">{t("cart.codeApply")}</button>
              </div>
              {codeError && <p id="promo-error" role="alert" className="mt-1.5 text-sm text-red-600 dark:text-red-400">{codeError}</p>}
            </form>
          )}
        </div>
      </section>

      <form onSubmit={checkout} className="card h-fit space-y-4 p-5 lg:sticky lg:top-24" noValidate>
        <h2 className="text-lg font-bold">{t("cart.checkout")}</h2>
        <div>
          <label className="label" htmlFor="contact-phone">{pick("Contact phone number", "លេខទូរសព្ទទំនាក់ទំនង")} *</label>
          <input
            id="contact-phone" className="input" type="tel" inputMode="tel" autoComplete="tel" maxLength={30} required
            value={contactPhone} onChange={(e) => setPhoneInput(e.target.value)} placeholder="012 345 678"
            aria-invalid={phoneChecked && phoneInvalid} aria-describedby={phoneChecked && phoneInvalid ? "contact-phone-error" : undefined}
          />
          {phoneChecked && phoneInvalid && <p id="contact-phone-error" role="alert" className="mt-1 text-xs text-red-600 dark:text-red-400">{pick("Enter a valid phone number we can call for delivery.", "សូមបញ្ចូលលេខទូរសព្ទត្រឹមត្រូវសម្រាប់ទំនាក់ទំនងពេលដឹកជញ្ជូន។")}</p>}
        </div>
        <DeliveryAddressField key={`${userId ?? "guest"}:${store.id}`} id="address" value={address} onChange={setAddress} invalid={addressError} onInvalidChange={setAddressError} onDetectingChange={setDetectingAddress} />
        <div>
          <span className="label">{t("cart.payment")}</span>
          <div className="grid grid-cols-3 gap-2">
            {PAYMENTS.map((p) => (
              <button
                type="button" key={p.value} onClick={() => setPayment(p.value)} aria-pressed={method === p.value}
                disabled={p.value === "Wallet" && !hasWallet}
                title={p.value === "Wallet" && !hasWallet ? t("wallet.loginToUse") : undefined}
                className={`rounded-xl border px-2 py-2.5 text-sm font-medium disabled:cursor-not-allowed disabled:opacity-50 ${method === p.value ? "border-brand bg-brand-soft text-brand" : "border-border"}`}
              >
                <span aria-hidden>{p.icon}</span> {t(p.label)}
              </button>
            ))}
          </div>
          <div className="mt-3"><CurrencyPicker value={currency} onChange={setCurrency} usd={total} disabled={method === "Wallet"} hint={method === "Wallet" ? t("currency.walletUsd") : undefined} /></div>
          {method === "Card" && <div className="mt-3"><CardPaymentFields value={card} onChange={setCard} showAllErrors={cardChecked} /></div>}
          {/* Checked live against the current total, so it updates as soon as the cart or balance changes. */}
          {!hasWallet && (
            <p className="mt-1.5 text-sm text-muted">
              🔒 <Link href="/login" className="font-semibold text-brand">{t("wallet.loginToUse")}</Link>
            </p>
          )}
          {method === "Wallet" && (
            walletShort ? (
              <p role="alert" className="mt-1.5 text-sm text-red-600 dark:text-red-400">
                {t("wallet.insufficient", { balance: money(balance) })}{" "}
                <Link href="/wallet" className="font-semibold underline">{t("wallet.topUp")}</Link>
              </p>
            ) : (
              <p className="mt-1.5 text-sm text-muted">{t("wallet.balanceLine", { balance: money(balance) })}</p>
            )
          )}
        </div>
        <div>
          <label className="label" htmlFor="note">{t("cart.note")}</label>
          <input id="note" maxLength={500} className="input" value={note} onChange={(e) => setNote(e.target.value)} placeholder={t("cart.notePh")} />
        </div>
        <div>
          <span className="label">{t("cart.tip")}</span>
          <div className="grid grid-cols-4 gap-2" role="group" aria-label={t("cart.tip")}>
            {TIP_OPTIONS.map((amount) => (
              <button
                type="button" key={amount} onClick={() => setTip(amount)} aria-pressed={tip === amount}
                className={`rounded-xl border py-2 text-sm font-medium ${tip === amount ? "border-brand bg-brand-soft text-brand" : "border-border"}`}
              >
                {amount === 0 ? t("cart.noTip") : money(amount)}
              </button>
            ))}
          </div>
        </div>
        {storeClosed && store.hours && (
          <p role="alert" className="rounded-xl bg-red-50 px-3 py-2 text-sm text-red-700 dark:bg-red-950 dark:text-red-300">
            {t("hours.closedCheckout", { store: store.name, time: formatTime(store.hours.open, dateLocale) })}
          </p>
        )}
        {amountToUnlock > 0 && (
          <p className="rounded-xl bg-accent/15 px-3 py-2 text-sm">{t("cart.promoUnlock", { amount: money(amountToUnlock), promo: promoLabel })}</p>
        )}
        {buyGetGap > 0 && (
          <p className="rounded-xl bg-accent/15 px-3 py-2 text-sm">{t("cart.promoBuyGet", { promo: promoLabel, n: buyGetGap })}</p>
        )}
        <dl className="space-y-1 border-t border-border pt-4 text-sm">
          <div className="flex justify-between"><dt className="text-muted">{t("cart.subtotal")}</dt><dd>{money(subtotal)}</dd></div>
          {discount > 0 && (
            <div className="flex justify-between font-medium text-brand">
              <dt>{t("cart.promo", { promo: promoLabel })}</dt><dd>−{money(discount)}</dd>
            </div>
          )}
          {codeDiscount > 0 && (
            <div className="flex justify-between font-medium text-brand">
              <dt>{t("cart.promo", { promo: promoCode ?? "" })}</dt><dd>−{money(codeDiscount)}</dd>
            </div>
          )}
          <div className="flex justify-between">
            <dt className="text-muted">{t("cart.deliveryFee")}</dt>
            <dd>
              {deliveryFee === 0 && normalFee > 0 ? (
                <><s className="mr-1.5 text-muted">{money(normalFee)}</s><span className="font-medium text-brand">{t("cart.free")}</span></>
              ) : money(deliveryFee)}
            </dd>
          </div>
          {tip > 0 && (
            <div className="flex justify-between"><dt className="text-muted">{t("cart.tipLine")}</dt><dd>{money(tip)}</dd></div>
          )}
          <div className="flex justify-between pt-1 text-base font-bold"><dt>{t("cart.total")}</dt><dd>{money(total)}</dd></div>
          {currency === "KHR" && <div className="flex justify-between font-semibold text-brand"><dt>{t("currency.payIn")} KHR</dt><dd>{formatPaid(total, "KHR")}</dd></div>}
        </dl>
        <button type="submit" className="btn-primary w-full" disabled={detectingAddress || storeClosed || (method === "Wallet" && walletShort)}>{t("cart.placeOrder", { total: formatPaid(total, currency) })}</button>
      </form>
    </div>
  );
}
