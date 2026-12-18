"use client";

import { useState } from "react";
import type { Ride } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useNow } from "@/lib/clock";
import { useT } from "@/lib/i18n";
import { cancellationFee, countdown, noShowFrom } from "@/lib/ride-safety";
import { toast } from "@/lib/toast";

/**
 * For the assigned driver or ride merchant while heading to the pickup: report arrival, then report a
 * no-show after waiting five minutes. The passenger is charged the cancellation fee for a no-show.
 */
export default function RidePickupControls({ ride, onChange }: { ride: Ride; onChange: () => void | Promise<void> }) {
  const { api } = useAuth();
  const { t, pick, dateLocale } = useT();
  const now = useNow();
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [error, setError] = useState("");
  if (ride.status !== "Accepted") return null;
  const from = noShowFrom(ride);
  const waiting = from !== null && now > 0 && now < from;
  const fee = cancellationFee(ride);

  async function run(work: () => Promise<unknown>, done: string) {
    if (busy) return;
    setBusy(true);
    setError("");
    try { await work(); toast(done); await onChange(); }
    catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); setConfirming(false); }
  }

  return <div className="space-y-2 rounded-xl border border-border p-3">
    {!ride.arrivedAt
      ? <button type="button" className="btn-outline" disabled={busy} onClick={() => void run(() => api.rideAtPickup(ride.id), pick("The passenger was told you have arrived.", "អ្នកដំណើរត្រូវបានជូនដំណឹងថាអ្នកបានមកដល់។"))}>
          📍 {pick("I've arrived at the pickup point", "ខ្ញុំបានមកដល់ទីតាំងទទួលហើយ")}
        </button>
      : <>
          <p className="text-sm text-muted">{pick(`Waiting for the passenger since ${new Date(ride.arrivedAt).toLocaleTimeString(dateLocale, { hour: "2-digit", minute: "2-digit" })}.`,
            `កំពុងរង់ចាំអ្នកដំណើរតាំងពី ${new Date(ride.arrivedAt).toLocaleTimeString(dateLocale, { hour: "2-digit", minute: "2-digit" })}។`)}</p>
          {confirming
            ? <div className="flex flex-wrap gap-2">
                <button type="button" className="btn-primary h-auto min-h-11 py-2" disabled={busy}
                  onClick={() => void run(() => api.updateRideStatus(ride.id, "Cancelled", undefined, { reason: "no-show" }), pick("No-show reported.", "បានរាយការណ៍ថាអ្នកដំណើរមិនមក។"))}>
                  {fee > 0 ? pick(`Confirm no-show · passenger pays ${money(fee)}`, `បញ្ជាក់ថាមិនមក · អ្នកដំណើរបង់ ${money(fee)}`) : pick("Confirm no-show", "បញ្ជាក់ថាមិនមក")}
                </button>
                <button type="button" className="btn-outline" onClick={() => setConfirming(false)}>{t("common.cancel")}</button>
              </div>
            : <button type="button" className="btn-outline" disabled={busy || waiting || from === null} onClick={() => setConfirming(true)}>
                {pick("Passenger didn't come", "អ្នកដំណើរមិនមក")}{waiting && ` · ${countdown(from! - now)}`}
              </button>}
        </>}
    {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{error}</p>}
  </div>;
}
