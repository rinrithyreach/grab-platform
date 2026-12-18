"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import type { Ride, RideSafetyStatus, SosReport } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { useNow } from "@/lib/clock";
import { useT } from "@/lib/i18n";
import { EMERGENCY_NUMBERS, smsLink, sosAvailable, tripMessage } from "@/lib/ride-safety";
import { toast } from "@/lib/toast";

/** The browser's position, or null when it is refused, unavailable or too slow. */
function position(): Promise<SosReport> {
  if (typeof navigator === "undefined" || !("geolocation" in navigator)) return Promise.resolve({});
  return new Promise((resolve) => navigator.geolocation.getCurrentPosition(
    (p) => resolve({ latitude: p.coords.latitude, longitude: p.coords.longitude, accuracy: Math.min(p.coords.accuracy, 100000) }),
    () => resolve({}), { enableHighAccuracy: true, timeout: 10_000, maximumAge: 30_000 }));
}

/**
 * The SOS button for a ride's passenger, driver or ride merchant. Emergency numbers show immediately and
 * work without a connection. Alerting the safety team is a separate, deliberate tap; it sends the
 * current location when the browser allows it, and gives passengers a live trip link to pass on.
 * The other person on the ride is not told.
 */
export default function RideSos({ ride, passenger }: { ride: Ride; passenger: boolean }) {
  const { api } = useAuth();
  const { t, pick } = useT();
  const now = useNow();
  const dialog = useRef<HTMLDialogElement>(null);
  const [open, setOpen] = useState(false);
  const [status, setStatus] = useState<RideSafetyStatus | null>(null);
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  // While the panel is open, keep the alert status current so acknowledgement shows up.
  useEffect(() => {
    if (!open) return;
    const ctrl = new AbortController();
    const read = () => api.rideSafety(ride.id, ctrl.signal).then(setStatus, (err) => { if (!ctrl.signal.aborted) setError(errorMessage(err, t)); });
    void read();
    const timer = window.setInterval(read, 10_000);
    return () => { ctrl.abort(); window.clearInterval(timer); };
  }, [api, open, ride.id, t]);

  if (!sosAvailable(ride, now)) return null;

  async function alertTeam() {
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const text = message.trim();
      // Send at once without waiting for GPS, then add the location to the same alert.
      setStatus(await api.raiseSos(ride.id, text ? { message: text } : {}));
      setMessage("");
      const where = await position();
      if (where.latitude !== undefined) setStatus(await api.raiseSos(ride.id, where));
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }

  const alert = status?.alert && status.alert.status !== "Resolved" ? status.alert : null;
  const link = status?.shareKey && typeof window !== "undefined" ? `${window.location.origin}/track#${status.shareKey}` : "";
  const body = link ? tripMessage(link, pick) : "";

  async function shareLink() {
    if (!link) return;
    try {
      if (navigator.share) await navigator.share({ text: body });
      else { await navigator.clipboard.writeText(link); toast(pick("Trip link copied.", "បានចម្លងតំណដំណើរ។")); }
    } catch { /* The person closed the share sheet. */ }
  }

  return <>
    <button type="button" onClick={() => { setOpen(true); dialog.current?.showModal(); }}
      className="inline-flex h-9 items-center gap-1 rounded-full bg-red-600 px-4 text-sm font-bold text-white shadow-sm hover:bg-red-700 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-red-600"
      aria-haspopup="dialog">
      <span aria-hidden>🆘</span> SOS
    </button>
    <dialog ref={dialog} onClose={() => setOpen(false)} aria-labelledby={`sos-${ride.id}`}
      className="card m-auto w-[calc(100%_-_2rem)] max-w-md p-6 text-foreground shadow-2xl backdrop:bg-black/70">
      <h2 id={`sos-${ride.id}`} className="text-xl font-bold text-red-600 dark:text-red-400">{pick("Emergency help", "ជំនួយបន្ទាន់")}</h2>
      <p className="mt-1 text-sm text-muted">{pick("In immediate danger, call 117 first.", "ប្រសិនបើមានគ្រោះថ្នាក់ភ្លាមៗ សូមហៅលេខ 117 ជាមុនសិន។")}</p>
      <ul className="mt-4 grid grid-cols-3 gap-2">
        {EMERGENCY_NUMBERS.map((n) => <li key={n.number}>
          <a href={`tel:${n.number}`} className="flex flex-col items-center rounded-xl bg-red-50 p-3 text-center font-bold text-red-700 ring-1 ring-red-200 dark:bg-red-950 dark:text-red-300 dark:ring-red-900">
            <span className="text-2xl">{n.number}</span><span className="text-xs">{pick(n.en, n.km)}</span>
          </a>
        </li>)}
      </ul>

      <section className="mt-5 space-y-2" aria-live="polite">
        <h3 className="font-semibold">{pick("Grab safety team", "ក្រុមសុវត្ថិភាព Grab")}</h3>
        {alert && <p role="status" className="rounded-xl bg-brand-soft p-3 text-sm font-medium">
          {alert.status === "Acknowledged"
            ? pick("Our safety team has seen your alert and is following up.", "ក្រុមសុវត្ថិភាពបានឃើញការជូនដំណឹងរបស់អ្នក ហើយកំពុងតាមដាន។")
            : pick("Safety team alerted. You can send more details below.", "បានជូនដំណឹងក្រុមសុវត្ថិភាពហើយ។ អ្នកអាចផ្ញើព័ត៌មានបន្ថែមខាងក្រោម។")}
        </p>}
        <textarea className="input min-h-20" maxLength={300} value={message} onChange={(e) => setMessage(e.target.value)}
          aria-label={pick("What is happening? (optional)", "តើមានអ្វីកើតឡើង? (ស្រេចចិត្ត)")} placeholder={pick("What is happening? (optional)", "តើមានអ្វីកើតឡើង? (ស្រេចចិត្ត)")} />
        <button type="button" className="w-full rounded-full bg-red-600 py-3 font-bold text-white hover:bg-red-700 disabled:opacity-60" disabled={busy} onClick={() => void alertTeam()}>
          {busy ? pick("Sending…", "កំពុងផ្ញើ…") : alert ? pick("Send an update", "ផ្ញើព័ត៌មានថ្មី") : pick("Alert the safety team", "ជូនដំណឹងក្រុមសុវត្ថិភាព")}
        </button>
        <p className="text-xs text-muted">{pick("Your location is included when your browser allows it. The other person on this ride is not told.", "ទីតាំងរបស់អ្នកត្រូវបានភ្ជាប់ នៅពេលកម្មវិធីរុករកអនុញ្ញាត។ អ្នកផ្សេងទៀតក្នុងការធ្វើដំណើរនេះមិនត្រូវបានប្រាប់ទេ។")}</p>
      </section>

      {passenger && <section className="mt-5 space-y-2">
        <h3 className="font-semibold">{pick("Share your trip", "ចែករំលែកដំណើររបស់អ្នក")}</h3>
        {link && <div className="flex flex-wrap gap-2">
          <button type="button" className="btn-outline h-9 text-sm" onClick={() => void shareLink()}>{pick("Share trip link", "ចែករំលែកតំណដំណើរ")}</button>
          {status?.contact && <>
            <a className="btn-outline h-9 text-sm" href={smsLink(status.contact.phone, body)}>{pick(`Text ${status.contact.name}`, `ផ្ញើសារទៅ ${status.contact.name}`)}</a>
            <a className="btn-outline h-9 text-sm" href={`tel:${status.contact.phone}`}>{pick(`Call ${status.contact.name}`, `ហៅទៅ ${status.contact.name}`)}</a>
          </>}
        </div>}
        {!link && <p className="text-sm text-muted">{pick("Alerting the safety team also creates a live trip link you can send.", "ការជូនដំណឹងក្រុមសុវត្ថិភាព ក៏បង្កើតតំណដំណើរផ្ទាល់ដែលអ្នកអាចផ្ញើបានដែរ។")}</p>}
        {status && !status.contact && <Link href="/profile#safety" className="text-sm text-brand underline">{pick("Add an emergency contact", "បន្ថែមអ្នកទំនាក់ទំនងបន្ទាន់")}</Link>}
      </section>}

      {error && <p role="alert" className="mt-3 text-sm text-red-600 dark:text-red-400">{error}</p>}
      <button type="button" className="btn-outline mt-6 w-full" onClick={() => dialog.current?.close()}>{t("common.close")}</button>
    </dialog>
  </>;
}
