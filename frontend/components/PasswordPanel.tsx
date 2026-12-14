"use client";

import Link from "next/link";
import { useState } from "react";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { usePlatformSettings } from "@/lib/platform";
import BackButton from "./BackButton";

export default function PasswordPanel({ recover = false }: { recover?: boolean }) {
  const { user, ready } = useAuth();
  const { t, pick } = useT();
  const [done, setDone] = useState(false);
  return <div className="mx-auto max-w-lg space-y-5 px-4 py-10">
    <BackButton href={recover ? "/login" : "/profile"} />
    <h1 className="text-3xl font-bold">{t(recover ? "auth.forgot" : "auth.security")}</h1>
    {done ? <section className="card space-y-3 p-6"><p role="status">{pick("Password updated. Sign in again.", "បានប្តូរពាក្យសម្ងាត់។ សូមចូលម្ដងទៀត។")}</p><Link href="/login" className="btn-primary">{t("nav.login")}</Link></section>
      : !ready ? t("common.loading") : recover || user && user.role !== "Admin" ?
      <PasswordForm key={user?.id} recover={recover} onSaved={() => setDone(true)} /> :
      <Link href={user ? "/admin?section=profile" : "/login"} className="btn-primary">{t(user ? "profile.title" : "nav.login")}</Link>}
  </div>;
}

function PasswordForm({ recover, onSaved }: { recover: boolean; onSaved: () => void }) {
  const { user, api, logout } = useAuth();
  const { t, pick, dateLocale } = useT();
  const settings = usePlatformSettings();
  const [backup, setBackup] = useState(false);
  const [issued, setIssued] = useState<{ code: string; expiresAt: string }>();
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  async function submit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const values = new FormData(form);
    const get = (key: string) => String(values.get(key) ?? "");
    setError("");
    if (!backup && get("password") !== get("repeat")) {
      setError(pick("Passwords must match.", "ពាក្យសម្ងាត់មិនដូចគ្នា។")); return;
    }
    setBusy(true);
    try {
      if (backup) setIssued(await api.backupCode(get("current")));
      else {
        if (recover) await api.resetPassword(get("phone"), get("code"), get("password"));
        else await api.changePassword(get("current"), get("password"));
        onSaved();
        if (user) logout();
      }
      form.reset();
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }
  return <form onSubmit={submit} className="card p-6">
    <fieldset className="space-y-4" disabled={busy}>
      {!recover && <div className="flex gap-2">{[false,true].map(mode =>
        <button key={String(mode)} type="button" className={backup === mode ? "btn-primary text-sm" : "btn-outline text-sm"}
          onClick={() => { setBackup(mode); setError(""); setIssued(undefined); }}>
          {mode ? pick("Recovery code","កូដស្ដារគណនី") : pick("Change password","ប្តូរពាក្យសម្ងាត់")}
        </button>)}</div>}
      {recover ? <>
        <p className="text-sm text-muted">{pick("Enter your saved recovery code. If you lost it, ask a platform administrator to verify your identity and issue a temporary code.", "បញ្ចូលកូដស្ដារគណនី។ បើបាត់ សូមទាក់ទងអ្នកគ្រប់គ្រងដើម្បីផ្ទៀងផ្ទាត់ និងទទួលកូដថ្មី។")}
          {settings?.supportPhone && <a className="ml-1 text-brand underline" href={`tel:${settings.supportPhone}`}>{settings.supportPhone}</a>}</p>
        <label className="label">{t("auth.phone")}<input className="input mt-1" type="tel" name="phone" required autoComplete="username" /></label>
        <label className="label">{pick("Recovery code","កូដស្ដារគណនី")}<input className="input mt-1" name="code" required maxLength={64} autoComplete="one-time-code" /></label>
      </> : <label className="label">{pick("Current password","ពាក្យសម្ងាត់បច្ចុប្បន្ន")}<input className="input mt-1" type="password" name="current" required autoComplete="current-password" /></label>}
      {backup ? <p className="text-sm text-muted">{pick("Save this one-time code somewhere private. Generating a new code replaces the previous one.", "រក្សាកូដនេះជាសម្ងាត់។ កូដថ្មីជំនួសកូដចាស់។")}</p> :
        ["password", "repeat"].map((key, index) => <label key={key} className="label">
          {index ? pick("Confirm password","បញ្ជាក់ពាក្យសម្ងាត់") : pick("New password (12–128 characters)","ពាក្យសម្ងាត់ថ្មី (១២–១២៨ តួអក្សរ)")}
          <input className="input mt-1" type="password" name={key} autoComplete="new-password" required minLength={12} maxLength={128} />
        </label>)}
      {error && <p role="alert" className="text-sm text-red-600">{error}</p>}
      <button className="btn-primary w-full">{busy ? t("common.loading") : backup ? pick("Generate code","បង្កើតកូដ") : t("profile.save")}</button>
      {issued && <div className="rounded-xl bg-brand-soft p-4" role="status"><code className="select-all break-all">{issued.code}</code>
        <p className="mt-2 text-sm">{pick("Expires","ផុតកំណត់")} {new Date(issued.expiresAt).toLocaleDateString(dateLocale)}</p></div>}
    </fieldset>
  </form>;
}
