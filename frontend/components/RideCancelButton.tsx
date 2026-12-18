"use client";

import { useRef, useState } from "react";
import { ApiError, type Ride, type RideCancellationQuote } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import { quoteMessage } from "@/lib/ride-safety";
import { toast } from "@/lib/toast";

const PASSENGER_REASONS = [
  ["Plans changed", "ផែនការបានផ្លាស់ប្តូរ"],
  ["Driver is too far away", "អ្នកបើកបរនៅឆ្ងាយពេក"],
  ["Booked by mistake", "កក់ដោយច្រឡំ"],
  ["Driver asked me to cancel", "អ្នកបើកបរសុំឱ្យខ្ញុំបោះបង់"],
] as const;
const DRIVER_REASONS = [
  ["Vehicle problem", "បញ្ហាយានយន្ត"],
  ["Can't reach the pickup point", "មិនអាចទៅដល់ទីតាំងទទួលបាន"],
  ["Passenger asked me to cancel", "អ្នកដំណើរសុំឱ្យបោះបង់"],
] as const;

/**
 * Cancel a live ride. Passengers see the fee quote first and confirm that exact amount; the server
 * refuses a cancellation whose fee changed since the quote, and the dialog then shows the new quote.
 */
export default function RideCancelButton({ ride, role, onCancelled, className = "btn-outline h-9 text-sm" }:
  { ride: Ride; role: "Customer" | "Driver" | "Merchant"; onCancelled: (ride: Ride) => void | Promise<void>; className?: string }) {
  const { api } = useAuth();
  const { t, pick, dateLocale } = useT();
  const dialog = useRef<HTMLDialogElement>(null);
  const [quote, setQuote] = useState<RideCancellationQuote | null>(null);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const passenger = role === "Customer";
  const reasons = passenger ? PASSENGER_REASONS : DRIVER_REASONS;
  const time = (iso: string) => new Date(iso).toLocaleTimeString(dateLocale, { hour: "2-digit", minute: "2-digit" });

  async function loadQuote() {
    setQuote(null);
    setError("");
    try { setQuote(await api.rideCancellation(ride.id)); }
    catch (err) { setError(errorMessage(err, t)); }
  }

  function open() {
    setReason("");
    dialog.current?.showModal();
    void loadQuote();
  }

  async function confirm() {
    if (!quote || busy) return;
    setBusy(true);
    setError("");
    try {
      const updated = await api.updateRideStatus(ride.id, "Cancelled", undefined,
        { ...(reason && { reason }), ...(passenger && quote.fee > 0 && { acceptFee: quote.fee }) });
      dialog.current?.close();
      toast(t("rides.cancelled"));
      await onCancelled(updated);
    } catch (err) {
      setError(errorMessage(err, t));
      // The quote may have changed (for example the free period ended): show the current one.
      if (err instanceof ApiError && err.status === 409) void api.rideCancellation(ride.id).then(setQuote, () => undefined);
    } finally { setBusy(false); }
  }

  const fee = passenger ? quote?.fee ?? 0 : 0;
  return <>
    <button type="button" className={className} onClick={open}>{t("rides.cancel")}</button>
    <dialog ref={dialog} aria-labelledby={`cancel-${ride.id}`} className="card m-auto w-[calc(100%_-_2rem)] max-w-md p-6 text-foreground shadow-2xl backdrop:bg-black/60">
      <h2 id={`cancel-${ride.id}`} className="text-xl font-bold">{pick("Cancel this ride?", "បោះបង់ការធ្វើដំណើរនេះ?")}</h2>
      <div aria-live="polite" className="mt-3 min-h-12 text-sm">
        {!quote && !error && <p className="text-muted">{t("common.loading")}</p>}
        {quote && (passenger
          ? <p className={fee > 0 ? "rounded-xl bg-amber-50 p-3 text-amber-900 dark:bg-amber-950 dark:text-amber-200" : "text-muted"}>{quoteMessage(quote, !!ride.arrivedAt, pick, time, money)}</p>
          : <p className="text-muted">{pick("The passenger is not charged when you cancel. If they did not come, use “Passenger didn't come” instead.", "អ្នកដំណើរមិនត្រូវបង់ទេ នៅពេលអ្នកបោះបង់។ ប្រសិនបើពួកគេមិនមក សូមប្រើ “អ្នកដំណើរមិនមក” ជំនួសវិញ។")}</p>)}
      </div>
      <fieldset className="mt-4 space-y-2">
        <legend className="text-sm font-semibold">{pick("Reason (optional)", "មូលហេតុ (ស្រេចចិត្ត)")}</legend>
        {reasons.map(([en, km]) => <label key={en} className="flex items-center gap-2 text-sm">
          <input type="radio" name={`reason-${ride.id}`} checked={reason === en} onChange={() => setReason(en)} /> {pick(en, km)}
        </label>)}
      </fieldset>
      {error && <p role="alert" className="mt-3 text-sm text-red-600 dark:text-red-400">{error}</p>}
      <div className="mt-6 grid grid-cols-2 gap-3">
        <button type="button" className="btn-outline" onClick={() => dialog.current?.close()}>{pick("Keep ride", "រក្សាការធ្វើដំណើរ")}</button>
        <button type="button" className="btn-primary h-auto min-h-11 py-2" disabled={!quote || busy} onClick={() => void confirm()}>
          {fee > 0 ? pick(`Cancel and pay ${money(fee)}`, `បោះបង់ ហើយបង់ ${money(fee)}`) : pick("Cancel ride", "បោះបង់")}
        </button>
      </div>
    </dialog>
  </>;
}
