"use client";

import { useEffect, useState } from "react";
import { useAuth } from "@/lib/auth";
import type { DailyReport, OperationRow, QueueKind } from "@/lib/api";
import { useAdminT } from "@/lib/admin-i18n";
import { money } from "@/lib/brand";

function message(err: unknown) { return err instanceof Error ? err.message : "Please try again."; }

export function OperationsQueue({kind,canManage,revision,onSaved}:{kind:QueueKind;canManage:boolean;revision:number;onSaved:()=>void}) {
  const { api } = useAuth();
  const { a,locale } = useAdminT();
  const [page,setPage] = useState(1);
  const [rows,setRows] = useState<OperationRow[]>();
  const [error,setError] = useState("");
  const [busy,setBusy] = useState(false);
  useEffect(() => {
    const ctrl = new AbortController();
    api.queue(kind,ctrl.signal,page).then(data => {
      if (ctrl.signal.aborted) return;
      if (!data.length && page > 1) { setPage(page - 1); return; }
      setRows(data); setError("");
    })
      .catch(err => { if (!ctrl.signal.aborted) setError(message(err)); });
    return () => ctrl.abort();
  },[api,kind,revision,page]);

  function changePage(next: number) {
    setRows(undefined);
    setPage(next);
    setError("");
  }

  async function decide(e: React.FormEvent<HTMLFormElement>, row: OperationRow) {
    e.preventDefault();
    const action = ((e.nativeEvent as SubmitEvent).submitter as HTMLButtonElement | null)?.value;
    if (!action || busy) return;
    const reason = String(new FormData(e.currentTarget).get("reply"));
    if (kind === "refunds" && action === "Approved" && !window.confirm(`${a("Approve")} · ${money(row.total ?? 0)}?`)) return;
    setBusy(true); setError("");
    try { await api.decide(kind,row.id,action,reason); onSaved(); }
    catch (e) { setError(message(e)); }
    finally { setBusy(false); }
  }
  return <section className="admin-panel mb-5 space-y-4 p-5">
    <h2 className="text-lg font-bold">{a(kind === "merchants" ? "Merchant applications" : kind === "support" ? "Support tickets" : "Wallet refunds")}</h2>
    {error && <div className="admin-error" role="alert">{error}</div>}
    {!rows && !error && <p>{a("Loading workspace data…")}</p>}
    {rows?.length === 0 && <p>{a("Nothing here yet")}</p>}
    {rows?.slice(0,25).map(row => <details key={row.id + row.status} className="border-t border-current/10 pt-4">
      <summary className="cursor-pointer break-words font-semibold">{a(row.status)} · {row.title} {row.service} {row.total != null && money(row.total)}
        <span className="ml-2 text-xs font-normal">{new Date(row.createdAt).toLocaleString(locale)}</span></summary>
      <p className="my-2 break-all text-xs">#{row.id}</p>
      <p className="mb-3 whitespace-pre-wrap break-words">{row.body}</p>
      {row.reply && <p className="mb-3 break-words text-sm">{row.reply}</p>}
      {canManage && (["Pending","Open"].includes(row.status) || kind==="merchants") && <form className="admin-form" onSubmit={e => decide(e,row)}>
        <label>{a(kind==="support" ? "Customer reply" : "Reason")}<textarea required minLength={3} maxLength={300} name="reply" /></label>
        <div className="flex flex-wrap gap-2">
          <button className="admin-button primary" disabled={busy} value={kind==="support" ? "Resolved" : "Approved"}>{a(kind==="support" ? "Reply and resolve" : "Approve")}</button>
          {kind!=="support" && row.status==="Pending" && <button className="admin-button" value="Rejected" disabled={busy}>{a("Reject")}</button>}
        </div>
      </form>}
    </details>)}
    {(page > 1 || rows?.length === 26) && <div className="admin-pagination">
      <button type="button" className="admin-button" disabled={busy || page === 1} onClick={() => changePage(page - 1)}>{a("Previous")}</button>
      <span>{page}</span>
      <button type="button" className="admin-button" disabled={busy || rows?.length !== 26} onClick={() => changePage(page + 1)}>{a("Next")}</button>
    </div>}
  </section>;
}

export function AssistedReset() {
  const { api } = useAuth();
  const { a,locale } = useAdminT();
  const [result,setResult] = useState("");
  const [busy,setBusy] = useState(false);
  return <details className="admin-panel mb-5 p-5" onToggle={e => { if (!e.currentTarget.open) setResult(""); }}>
    <summary className="cursor-pointer font-bold">{a("Issue recovery code")}</summary>
    <form className="admin-form mt-4" onSubmit={async e => {
      e.preventDefault(); setBusy(true); setResult("");
      const form = e.currentTarget, data = new FormData(form);
      try {
        const issued = await api.assist(String(data.get("phone")),String(data.get("notes")));
        form.reset(); setResult(issued.code + " · " + new Date(issued.expiresAt).toLocaleString(locale));
      } catch (err) { setResult(message(err)); }
      finally { setBusy(false); }
    }}>
      <label>{a("Phone number")}<input required type="tel" name="phone" maxLength={30} /></label>
      <label>{a("Verification notes")}<input required name="notes" minLength={3} maxLength={300} /></label>
      <label><input type="checkbox" required /> {a("I verified the account holder independently and will share the code privately.")}</label>
      <button className="admin-button primary" disabled={busy}>{a("Issue recovery code")} · 15 min</button>
      {result && <code className="select-all break-all" role="status">{result}</code>}
    </form>
  </details>;
}

const value = (r:DailyReport) => r.food + r.shop + r.rides + r.parcels;
const columns = ["date","bookings","completed","food","shop","rides","parcels","refunds"] as const;
function download(rows:DailyReport[]) {
  const csv = [columns.join(","),...rows.map(row => columns.map(k=>row[k]).join(","))].join("\r\n");
  const href = URL.createObjectURL(new Blob([csv],{type:"text/csv;charset=utf-8"}));
  const link = document.createElement("a"); link.href = href; link.download = `bookings-${rows[0].date}.csv`;
  link.click(); setTimeout(()=>URL.revokeObjectURL(href),1000);
}

export function Analytics({revision}:{revision:number}) {
  const { api } = useAuth();
  const { a } = useAdminT();
  const [days,setDays] = useState(7);
  const [rows,setRows] = useState<DailyReport[]>([]);
  const [error,setError] = useState("");
  useEffect(() => {
    const ctrl = new AbortController();
    api.trends(days,ctrl.signal).then(data => { if (!ctrl.signal.aborted) { setRows(data); setError(""); } })
      .catch(err=> { if (!ctrl.signal.aborted) setError(message(err)); });
    return () => ctrl.abort();
  },[api,days,revision]);
  const sum = (f:(r:DailyReport)=>number) => rows.reduce((total,r)=>total+f(r),0);
  const gross=sum(value), refunds=sum(r=>r.refunds), orders=sum(r=>r.bookings);
  const max=Math.max(1,...rows.map(value));
  return <>
    <div className="mb-5 flex flex-wrap gap-2">
      {[7,30,90].map(n => <button key={n} aria-pressed={days===n} className={days===n ? "admin-button primary" : "admin-button"} onClick={()=>setDays(n)}>{n} {a("days")}</button>)}
      <button disabled={rows.length!==days} className="admin-button" onClick={()=>download(rows)}>{a("Export CSV")}</button>
    </div>
    {error ? <p className="admin-error" role="alert">{error}</p> : rows.length!==days ? <p>{a("Loading workspace data…")}</p> : <>
      <div className="admin-stats">
        {[[a("Booking value"),money(gross)],[a("Refunds"),money(refunds)],[a("Net value"),money(gross-refunds)],[a("Completion rate"),orders ? (100*sum(r=>r.completed)/orders).toFixed(1)+"%" : "—"]].map(([k,v]) =>
          <div className="admin-stat" key={k}><p>{k}</p><strong>{v}</strong></div>)}
      </div>
      <section className="admin-panel overflow-hidden">
        <div className="flex h-36 items-end gap-1 p-5">{rows.map(r =>
          <div className="min-w-0 flex-1 rounded-t bg-emerald-500" key={r.date} title={r.date+" · "+money(value(r))} style={{height: Math.max(1,value(r)/max*100)+"%"}} />)}</div>
        <div className="admin-table-scroll"><table className="admin-table">
          <thead><tr>{["Date","Bookings","Completed","GrabFood","Shop","GrabRide","Parcels","Refunds"].map(c => <th scope="col" key={c}>{a(c)}</th>)}</tr></thead>
          <tbody>{[...rows].reverse().map(r=><tr key={r.date}>{columns.map((key,i) => <td key={key}>{i<3 ? r[key] : money(Number(r[key]))}</td>)}</tr>)}</tbody>
        </table></div>
      </section>
    </>}
  </>;
}
