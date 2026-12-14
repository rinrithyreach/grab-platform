"use client";

import { useState, useEffect } from "react";
import type { ServerWallet } from "@/lib/api";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { money } from "@/lib/brand";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import TopUpDialog from "./TopUpDialog";

export default function MerchantWallet() {
  const { api } = useAuth();
  const { t,pick,dateLocale } = useT();
  const [data,setData] = useState<ServerWallet>();
  const [amount,setAmount] = useState<number>();
  const [revision,refresh] = useState(0);
  const [error,setError] = useState("");
  const [notice,setNotice] = useState("");
  useEffect(() => refreshWhileVisible(async signal => {
    try { const next = await api.serverWallet(signal); if (!signal.aborted) { setData(next); setError(""); } }
    catch (e) { if (!signal.aborted) setError(errorMessage(e,t)); }
  },10000),[api,revision,t]);
  async function check(id:string) {
    try { const r = await api.topUpStatus(id); setNotice(r.status); refresh(n=>n+1); }
    catch (e) { setNotice(errorMessage(e,t)); }
  }
  return <section className="card mt-5 space-y-4 p-5">
    <h2 className="text-lg font-bold">{pick("Merchant orders","ការបញ្ជាទិញពីអាជីវករ")} {data?.demo && "· Demo"}</h2>
    {error && <p role="alert">{error}</p>}
    {data ? <>
      <p className="text-3xl font-extrabold text-brand">{money(data.balance)}</p>
      <p className="text-sm text-muted">{pick("For GrabFood and GrabExpress partner checkout. Refunds return here.","បង់ប្រាក់សម្រាប់ហាងដៃគូ GrabFood និង GrabExpress និងទទួលប្រាក់សងវិញ។")}</p>
      <p className="text-sm font-semibold">{t("wallet.topUp")}</p>
      <div className="grid grid-cols-5 gap-2">{[1,5,10,20,50].map(n =>
        <button className="btn-outline px-1" key={n} onClick={() => setAmount(n)}>+${n}</button>)}</div>
      {data.pending.map(x => <button key={x.id} className="block text-sm text-brand underline" onClick={() => check(x.id)}>
        {pick("Check payment","ពិនិត្យការបង់ប្រាក់")} · {money(x.amount)} · {new Date(x.createdAt).toLocaleString(dateLocale)}</button>)}
      {notice && <p role="status">{notice}</p>}
      <ul className="divide-y divide-border">{data.txns.map(x => <li className="flex justify-between gap-3 py-3 text-sm" key={x.id}>
        <div className="min-w-0"><p className="break-words font-semibold">{x.description}</p><p className="text-xs text-muted">{new Date(x.createdAt).toLocaleString(dateLocale)} · #{x.reference.slice(0,8)}</p></div>
        <span className="font-bold">{x.amount < 0 ? "−" : "+"}{money(Math.abs(x.amount))}</span>
      </li>)}</ul>
      {amount && <TopUpDialog merchantWallet demo={data.demo} amount={amount} onClose={() => { setAmount(undefined); refresh(n=>n+1); }} />}
    </> : !error && t("common.loading")}
  </section>;
}
