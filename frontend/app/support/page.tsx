"use client";

import Link from "next/link";
import { useState, useEffect } from "react";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import type { SupportTicket } from "@/lib/api";
import BackButton from "@/components/BackButton";

export default function Support() {
  const { user, ready } = useAuth();
  const { t } = useT();
  return <div className="mx-auto max-w-2xl space-y-4 px-4 py-8">
    <BackButton href="/profile" />
    <h1 className="text-3xl font-bold">{t("help.title")}</h1>
    {!ready ? t("common.loading") : user ? <Inbox key={user.id} /> : <Link className="btn-primary" href="/login">{t("nav.login")}</Link>}
  </div>;
}

function Inbox() {
  const { api } = useAuth();
  const { t, pick, dateLocale } = useT();
  const [rows, setRows] = useState<SupportTicket[]>();
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [loadError, setLoadError] = useState("");
  useEffect(() => refreshWhileVisible(async signal => {
    try { const result = await api.tickets(signal); if (!signal.aborted) { setRows(result); setLoadError(""); } }
    catch (e) { if (!signal.aborted) setLoadError(errorMessage(e, t)); }
  }, 15000), [api, revision, t]);
  async function send(e: React.FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form = e.currentTarget, data = new FormData(form);
    setBusy(true); setError("");
    try {
      await api.openTicket(String(data.get("subject")), String(data.get("message")));
      form.reset(); setRevision(n => n + 1);
    } catch (e) { setError(errorMessage(e,t)); }
    finally { setBusy(false); }
  }
  return <>
    <form onSubmit={send} className="card space-y-4 p-5">
      <label className="label">{pick("Subject","ប្រធានបទ")}<input className="input mt-1" name="subject" minLength={3} maxLength={120} required /></label>
      <label className="label">{pick("Describe the issue. Include the order ID if helpful.","រៀបរាប់បញ្ហា និងលេខបញ្ជាទិញ។")}
        <textarea name="message" required minLength={5} maxLength={2000} className="input mt-1 min-h-28" /></label>
      <button disabled={busy} className="btn-primary">{pick("Submit ticket","ផ្ញើសំណើ")}</button>
      {error && <p role="alert">{error}</p>}
    </form>
    {loadError && <p role="alert">{loadError}</p>}
    {rows?.map(row => <article className="card space-y-2 break-words p-5" key={row.id}>
      <p className="text-xs font-bold text-brand">{row.reply ? pick("Resolved","បានដោះស្រាយ") : pick("Open","កំពុងរង់ចាំ")} · {new Date(row.createdAt).toLocaleString(dateLocale)}</p>
      <h2 className="font-bold">{row.subject}</h2><p className="whitespace-pre-wrap text-sm">{row.message}</p>
      {row.reply && <p className="rounded-xl bg-brand-soft p-4">{row.reply}</p>}
    </article>)}
  </>;
}
