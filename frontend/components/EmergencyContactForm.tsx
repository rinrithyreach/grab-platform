"use client";

import { useEffect, useState } from "react";
import type { EmergencyContact } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { toast } from "@/lib/toast";

/** The person the SOS screen offers to call or text a live trip link to. Saved on the account. */
export default function EmergencyContactForm() {
  const { api } = useAuth();
  const { t, pick } = useT();
  const [saved, setSaved] = useState<EmergencyContact | null | undefined>(undefined);
  const [name, setName] = useState("");
  const [phone, setPhone] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    const ctrl = new AbortController();
    api.emergencyContact(ctrl.signal).then(({ contact }) => {
      setSaved(contact);
      setName(contact?.name ?? "");
      setPhone(contact?.phone ?? "");
    }, (err) => { if (!ctrl.signal.aborted) { setSaved(null); setError(errorMessage(err, t)); } });
    return () => ctrl.abort();
  }, [api, t]);

  async function save(e: React.FormEvent, clear = false) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const { contact } = await api.saveEmergencyContact(clear ? { name: "", phone: "" } : { name: name.trim(), phone: phone.trim() });
      setSaved(contact);
      setName(contact?.name ?? "");
      setPhone(contact?.phone ?? "");
      toast(contact ? pick("Emergency contact saved.", "បានរក្សាទុកអ្នកទំនាក់ទំនងបន្ទាន់។") : pick("Emergency contact removed.", "បានលុបអ្នកទំនាក់ទំនងបន្ទាន់។"));
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }

  const unchanged = name.trim() === (saved?.name ?? "") && phone.trim() === (saved?.phone ?? "");
  return <section id="safety" className="card mt-4 scroll-mt-24 p-5">
    <h2 className="text-lg font-bold">{pick("Emergency contact", "អ្នកទំនាក់ទំនងបន្ទាន់")}</h2>
    <p className="mt-1 text-sm text-muted">{pick("During a ride, the SOS screen lets you call this person or text them a live trip link. Nothing is sent automatically.",
      "ក្នុងពេលធ្វើដំណើរ ផ្ទាំង SOS អនុញ្ញាតឱ្យអ្នកហៅទៅអ្នកនេះ ឬផ្ញើសារតំណដំណើរផ្ទាល់ទៅពួកគេ។ គ្មានអ្វីត្រូវបានផ្ញើដោយស្វ័យប្រវត្តិទេ។")}</p>
    {saved === undefined ? <p className="mt-3 text-sm text-muted">{t("common.loading")}</p> :
      <form className="mt-3 grid gap-3 sm:grid-cols-2" onSubmit={(e) => void save(e)}>
        <div>
          <label htmlFor="emergency-name" className="label">{pick("Name", "ឈ្មោះ")}</label>
          <input id="emergency-name" className="input" autoComplete="off" required minLength={2} maxLength={120} value={name} disabled={busy} onChange={(e) => setName(e.target.value)} />
        </div>
        <div>
          <label htmlFor="emergency-phone" className="label">{pick("Phone number", "លេខទូរស័ព្ទ")}</label>
          <input id="emergency-phone" className="input" type="tel" inputMode="tel" autoComplete="off" required maxLength={30} value={phone} disabled={busy} onChange={(e) => setPhone(e.target.value)} />
        </div>
        {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400 sm:col-span-2">{error}</p>}
        <div className="flex flex-wrap gap-2 sm:col-span-2">
          <button className="btn-primary" disabled={busy || unchanged}>{t(busy ? "profile.saving" : "profile.save")}</button>
          {saved && <button type="button" className="btn-outline" disabled={busy} onClick={(e) => void save(e, true)}>{pick("Remove", "លុប")}</button>}
        </div>
      </form>}
  </section>;
}
