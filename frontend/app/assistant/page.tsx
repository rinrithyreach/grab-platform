"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { money } from "@/lib/brand";
import { matchProducts, understand, type ShoppingQuery } from "@/lib/shopping-assistant";
import { partnerTotals, usePartnerCart } from "@/lib/partner-cart";
import { ApiError, type AssistantChatMessage, type MerchantOffer } from "@/lib/api";
import { PartnerAddButton } from "@/components/PartnerCartControls";
import MerchantOfferCard from "@/components/MerchantOfferCard";
import BackButton from "@/components/BackButton";
import Icon from "@/components/Icon";

/** source: who answered: Claude on the server, or the on-device model when Claude is unavailable. */
type Turn = { prompt: string; reply: string; query: ShoppingQuery; offers: MerchantOffer[]; hasMore: boolean; source: "claude" | "device" };

export default function AssistantPage() {
  const { user } = useAuth();
  return <ShoppingAssistant key={user?.id ?? "guest"} />;
}

function ShoppingAssistant() {
  const { api, user } = useAuth();
  const { t, pick, lang } = useT();
  const [message, setMessage] = useState("");
  // null until the server says whether Claude is available; false after it reports unavailable.
  const [claude, setClaude] = useState<boolean | null>(null);
  const [turns, setTurns] = useState<Turn[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const active = useRef<AbortController | null>(null);
  const { count, subtotal } = partnerTotals(usePartnerCart());
  const last = turns.at(-1);
  const examples = [
    pick("I'm hungry", "អាហារ"),
    pick("Something sweet", "បង្អែម"),
    pick("Compare burgers", "ប្រៀបធៀប burger"),
    pick("Drinks under $3", "ភេសជ្ជៈ ក្រោម ៣ ដុល្លារ"),
  ];
  useEffect(() => () => active.current?.abort(), []);
  useEffect(() => {
    const ctrl = new AbortController();
    api.assistantStatus(ctrl.signal).then(status => { if (!ctrl.signal.aborted) setClaude(status.available); })
      .catch(() => { if (!ctrl.signal.aborted) setClaude(false); });
    return () => ctrl.abort();
  }, [api]);

  async function ask(prompt: string) {
    if (!prompt.trim() || busy) return;
    const ctrl = new AbortController();
    active.current = ctrl;
    setBusy(true);
    setError("");
    try {
      const query = understand(prompt, last?.query);
      if (claude !== false) {
        try {
          const history: AssistantChatMessage[] = turns.slice(-5).flatMap(turn => [{ role: "user", text: turn.prompt }, { role: "assistant", text: turn.reply }]);
          const answer = await api.assistantChat({ messages: [...history, { role: "user", text: prompt }], lang }, ctrl.signal);
          if (ctrl.signal.aborted) return;
          setTurns(old => [...old.slice(-5), { prompt, reply: answer.message, query, offers: answer.products, hasMore: false, source: "claude" }]);
          setMessage("");
          return;
        } catch (e) {
          if (ctrl.signal.aborted) return;
          if (e instanceof ApiError && e.status === 400) throw e;
          // Unavailable: use the on-device model from now on. Busy (429): only for this message.
          if (!(e instanceof ApiError) || e.status !== 429) setClaude(false);
        }
      }
      const catalogue = new Map<string, MerchantOffer>();
      let limited = false;
      for (let page = 1; page <= 10; page++) {
        const products = await api.merchantOffers(undefined, page, ctrl.signal);
        if (ctrl.signal.aborted) return;
        for (const product of products) catalogue.set(product.id, product);
        if (products.length < 24) break;
        limited = page === 10;
      }
      const { total, offers, hasMore } = matchProducts([...catalogue.values()], query);
      const [first, second] = offers;
      const difference = first && second ? Math.round((second.price - first.price) * 100) / 100 : 0;
      let reply = !catalogue.size ? pick("There are no published partner products yet.", "មិនទាន់មានផលិតផលពីហាងដៃគូទេ។") :
        !first ? pick("I couldn't find another match in stock at an open store. Try a higher budget or a different product.",
          "ខ្ញុំរកមិនឃើញផលិតផលដែលមានស្តុកនៅហាងកំពុងបើកទេ។ សូមប្ដូរតម្លៃ ឬផលិតផល។") :
        pick(`I found ${total} matching products. These prices are before delivery and discounts.`,
          `ខ្ញុំរកឃើញផលិតផលចំនួន ${total}។ តម្លៃមិនទាន់រាប់ថ្លៃដឹក និងការបញ្ចុះតម្លៃ។`);
      if (query.compare && first && !query.page) {
        reply = pick(`${first.title} at ${first.merchant.businessName} has the lowest listed price at ${money(first.price)}.`,
          `${first.title} នៅ ${first.merchant.businessName} មានតម្លៃទាបបំផុត ${money(first.price)}។`);
        if (second) reply += " " + (difference > 0
          ? pick(`That saves ${money(difference)} compared with ${second.title} at ${second.merchant.businessName}.`,
            `ចំណេញ ${money(difference)} បើប្រៀបនឹង ${second.title} នៅ ${second.merchant.businessName}។`)
          : pick(`${second.title} at ${second.merchant.businessName} costs the same.`,
            `${second.title} នៅ ${second.merchant.businessName} មានតម្លៃដូចគ្នា។`));
      }
      if (limited) reply += " " + pick("I checked the latest 240 listings.", "ខ្ញុំបានពិនិត្យផលិតផលថ្មីបំផុត ២៤០។");
      setTurns(old => [...old.slice(-5), { prompt, reply, query, offers, hasMore, source: "device" }]);
      setMessage("");
    } catch (e) {
      if (!ctrl.signal.aborted) setError(errorMessage(e, t));
    } finally {
      if (!ctrl.signal.aborted) setBusy(false);
    }
  }

  return <div className="mx-auto max-w-5xl space-y-5 px-4 py-8">
    <div className="flex items-center justify-between gap-2">
      <BackButton href="/" />
      {user?.role==="Customer" && <Link className="btn-outline" href="/plus/shopping">Meal planner & basket comparison</Link>}
      <Link className="btn-outline text-sm" href="/cart"><Icon name="bag" /> {t("cart.title")} · {count} {count > 0 && money(subtotal)}</Link>
    </div>
    <header className="rounded-3xl bg-brand-soft p-6 sm:p-8">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-2xl font-bold sm:text-3xl">{pick("Shopping assistant", "ជំនួយការទិញទំនិញ")}</h1>
        <span className="rounded-full bg-surface px-3 py-1 text-xs font-bold text-brand">{claude ? "Claude AI" : pick("On-device AI", "AI លើឧបករណ៍")}</span>
      </div>
      <p className="mt-2 max-w-2xl text-sm">{pick("Tell me what you're looking for. I can compare prices at open partner stores, filter by budget and help you build a cart.",
        "ប្រាប់ខ្ញុំពីផលិតផលដែលអ្នកចង់បាន។ ខ្ញុំអាចប្រៀបធៀបតម្លៃនៅហាងដៃគូ តាមថវិកា និងជួយបន្ថែមទៅកន្ត្រក។")}</p>
      <p className="mt-2 text-xs text-muted">{claude
        ? pick("Your messages are sent to Claude, an AI by Anthropic, to search partner stores. Please don't include personal details. Prices are per item before delivery and discounts.",
          "សាររបស់អ្នកត្រូវបានផ្ញើទៅ Claude ដែលជា AI របស់ Anthropic ដើម្បីស្វែងរកនៅហាងដៃគូ។ សូមកុំដាក់ព័ត៌មានផ្ទាល់ខ្លួន។ តម្លៃក្នុងមួយមុខមិនទាន់រាប់ថ្លៃដឹក និងការបញ្ចុះតម្លៃ។")
        : pick("Your messages stay in this tab. Prices are per item before delivery and discounts.",
          "សាររបស់អ្នកនៅតែក្នុងផ្ទាំងនេះ។ តម្លៃក្នុងមួយមុខមិនទាន់រាប់ថ្លៃដឹក និងការបញ្ចុះតម្លៃ។")}</p>
    </header>
    <form className="card space-y-3 p-4" onSubmit={e => { e.preventDefault(); void ask(message); }}>
      <div className="flex items-center gap-2">
        <input className="input min-w-0 flex-1" maxLength={180} value={message} onChange={e => setMessage(e.target.value)}
          placeholder={pick("Try “Find rice under $5”", "ឧទាហរណ៍ “បាយ ក្រោម ៥ ដុល្លារ”")} disabled={busy}
          aria-label={pick("Ask about products", "សួរអំពីផលិតផល")} />
        <button className="btn-primary" disabled={busy || !message.trim()}>{pick("Ask", "សួរ")} <Icon name="arrow" /></button>
      </div>
      <div className="flex flex-wrap gap-2">
        {(!last ? examples : [pick("Compare prices", "ប្រៀបធៀប"), pick("Under $5", "ក្រោម ៥ ដុល្លារ"),
          ...(last.hasMore ? [pick("Show more", "បន្ថែម")] : [])]).map(prompt =>
          <button key={prompt} type="button" disabled={busy} className="rounded-full border border-border px-3 py-2 text-xs font-semibold hover:bg-brand-soft" onClick={() => void ask(prompt)}>{prompt}</button>)}
        {last && <button type="button" className="px-2 text-sm text-brand underline" disabled={busy} onClick={() => { setTurns([]); setMessage(""); setError(""); }}>
          {pick("Start over", "ចាប់ផ្ដើមឡើងវិញ")}
        </button>}
      </div>
    </form>
    {error && <p role="alert" className="text-red-600">{error}</p>}
    {busy && <p role="status" className="text-sm text-muted">{claude !== false ? pick("Claude is checking partner stores…", "Claude កំពុងពិនិត្យហាងដៃគូ…") : pick("Checking partner stores…", "កំពុងពិនិត្យហាងដៃគូ…")}</p>}
    {last && <section className="space-y-4">
      <p className="ml-auto w-fit max-w-[90%] break-words rounded-2xl rounded-tr-sm bg-brand px-4 py-2 text-white">{last.prompt}</p>
      <div className="max-w-3xl">
        <p role="status" className="whitespace-pre-line font-medium">{last.reply}</p>
        <p className="mt-1 text-xs text-muted">{last.source === "claude" ? pick("Answered by Claude. Check prices and options before you order.", "ឆ្លើយដោយ Claude។ សូមពិនិត្យតម្លៃ និងជម្រើសមុនពេលបញ្ជាទិញ។")
          : pick("Answered on this device.", "ឆ្លើយនៅលើឧបករណ៍នេះ។")}</p>
      </div>
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {last.offers.map(offer => <MerchantOfferCard key={offer.id} compact offer={offer}>
          <PartnerAddButton offer={offer} />
        </MerchantOfferCard>)}
      </div>
      {user?.role === "Customer" && count > 0 && <Link className="btn-primary" href="/cart">{t("store.viewCart")} · {money(subtotal)}</Link>}
      {!user && <Link href="/login" className="text-sm font-semibold text-brand underline">{pick("Sign in for multi-store checkout", "ចូលគណនីដើម្បីទូទាត់ពីច្រើនហាង")}</Link>}
      {turns.length > 1 && <details className="card p-4 text-sm">
        <summary className="cursor-pointer font-bold">{pick("Earlier messages", "សារមុនៗ")}</summary>
        {turns.slice(0, -1).map((turn, i) => <div key={i} className="mt-3 border-t border-border pt-3">
          <p className="font-bold">{turn.prompt}</p><p>{turn.reply}</p>
        </div>)}
      </details>}
    </section>}
  </div>;
}
