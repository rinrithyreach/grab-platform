"use client";

import { useState } from "react";
import { useAdminT } from "@/lib/admin-i18n";
import { money } from "@/lib/brand";
import DemandMap from "../DemandMap";
import { useResource } from "../Workspace";

type Dispatch={id:string;businessName:string;deliveryIssue:string|null;status:string};
type Feedback={id:string;store:string;rating:number;comment:string;isHidden:boolean;listingId:string|null;rideId:string|null};
type Finance={
  demo:boolean;rate:number;manage:boolean;
  rows:{source:string;refund:boolean;gross:number;fee:number}[];
  pending:{id:string;status:string;amount:number;note?:string;fullName:string;userId:string;role:string;createdAt:string}[];
  checks:{id:string;amount:number;expiresAt:string}[];
};

export function DispatchPanel({manage}:{manage:boolean}){
  const {data,post,busy,notice}=useResource<Dispatch[]>("admin/dispatch",8000);
  const {a}=useAdminT();
  return <><DemandMap /><section className="admin-panel mb-5 space-y-3 p-5">
    <h2 className="font-bold">{a("Assigned food deliveries")}</h2>{notice}
    {!data?.length && <p>{a("No records")}</p>}
    {data?.map(x=><div className="flex flex-wrap items-center justify-between gap-2 border-t border-border py-3" key={x.id}>
      <div>#{x.id.slice(0,8)} · {x.businessName} · {x.status}<p>{x.deliveryIssue}</p></div>
      {manage && <button className="admin-button" disabled={busy} onClick={()=>{
        const returned=x.status==="OnTheWay";
        const reason=window.prompt(a(returned?"Verify the return to the store and enter a reason":"Reason for reassignment"));
        if(reason) void post("driver-jobs/"+x.id+"/issue",{reason,returned});
      }}>{a(x.status==="OnTheWay"?"Confirm return":"Reassign driver")}</button>}
    </div>)}
  </section></>;
}

export function FeedbackPanel({manage}:{manage:boolean}){
  const [page,change]=useState(1);
  const {data,post,busy,notice}=useResource<Feedback[]>("admin/feedback?page="+page);
  const {a}=useAdminT();
  return <section className="admin-panel mb-5 space-y-3 p-5">
    <h2 className="font-bold">{a("Merchant and product reviews")}</h2>{notice}
    {!data?.length && <p>{a("No records")}</p>}
    {data?.slice(0,20).map(row=><div className="flex flex-wrap items-center justify-between gap-3 border-t border-border py-3" key={row.id}>
      <div className="min-w-0 break-words"><strong>{row.store} · {row.rating}/5</strong> · {row.rideId?"GrabRide":row.listingId?"#"+row.listingId.slice(0,8):a("Merchant")} {row.isHidden&&a("Hidden")}
        <p>{row.comment}</p></div>
      {manage&&<button disabled={busy} className="admin-button" onClick={()=>{
        const reason=window.prompt(a("Reason"));
        if(reason)void post("admin/feedback/"+row.id,{action:row.isHidden?"Restore":"Hide",reason});
      }}>{a(row.isHidden?"Restore":"Hide")}</button>}
    </div>)}
    {(page>1 || data?.length===21)&&<div className="flex gap-3">
      <button className="admin-button" disabled={page<=1} onClick={()=>change(page-1)}>{a("Previous")}</button>
      <button className="admin-button" disabled={data?.length!==21} onClick={()=>change(page+1)}>{a("Next")}</button></div>}
  </section>;
}

export function FinancePanel(){
  const [days,setDays]=useState(30);
  const {data,post,busy,notice}=useResource<Finance>("admin/finance?days="+days);
  const {a,locale}=useAdminT();
  if(!data)return notice;
  const net=data.rows.reduce((s,x)=>s+x.gross,0);
  const fees=data.rows.reduce((s,x)=>s+x.fee,0);
  const csv=["Source,Refund,Gross,Commission,Net",...data.rows.map(x=>[x.source,x.refund,x.gross,x.fee,(x.gross-x.fee).toFixed(2)].join(","))].join("\r\n");
  return <section className="admin-panel mb-5 space-y-5 p-5">
    <header className="flex flex-wrap items-center gap-3">
      <h2 className="mr-auto text-lg font-bold">{a("Wallet settlement")} {data.demo && "· Demo"}</h2>
      <select className="admin-button" value={days} onChange={e=>setDays(Number(e.target.value))}>{[7,30,90].map(n=><option key={n} value={n}>{n} {a("days")}</option>)}</select>
      <a className="admin-button" href={"data:text/csv;charset=utf-8,"+encodeURIComponent(csv)} download={"wallet-"+days+".csv"}>{a("Export CSV")}</a>
    </header>
    {notice}
    <div className="grid gap-4 sm:grid-cols-3">{[[a("Sales after refunds"),net],[a("Commission"),fees],[a("Partner earnings"),net-fees]].map(([name,value])=>
      <div className="rounded-xl border border-border p-4" key={name}><p>{name}</p><strong className="text-2xl">{money(Number(value))}</strong></div>)}</div>
    {data.manage && <form key={data.rate} className="admin-form" onSubmit={e=>{
      e.preventDefault(); const rate=Number(new FormData(e.currentTarget).get("rate"));
      if(window.confirm(a("Apply to future wallet sales?")+" "+rate+"%"))void post("admin/finance/rate",{rate});
    }}>
      <label>{a("Commission on merchandise")} (%)<input required type="number" defaultValue={data.rate} min="0" max="100" step="0.01" name="rate"/></label>
      <button disabled={busy} className="admin-button primary">{a("Save changes")}</button>
    </form>}
    <h3 className="font-bold">{a("Payout requests")}</h3>
    <p className="text-sm">{a("Record a transfer only after payment. This action does not send money.")}</p>
    {!data.pending.length && <p>{a("No records")}</p>}
    {data.pending.map(p=><div className="border-t border-border pt-3" key={p.id}>
      <strong>{p.fullName} · {p.role} · {money(p.amount)}</strong> · {a(p.status)} · {new Date(p.createdAt).toLocaleDateString(locale)}
      <p className="break-words text-xs">{p.userId} · {p.note}</p>
      {data.manage && p.status==="Pending" && <div className="mt-2 flex gap-3">{[true,false].map(paid=>
        <button key={String(paid)} className="admin-button" disabled={busy} onClick={()=>{
          const note=window.prompt(a(paid?"Transfer reference":"Reason"));
          if(note)void post("admin/finance/"+p.id,{paid,note});
        }}>{a(paid?"Record payout":"Reject")}</button>)}</div>}
    </div>)}
    <details><summary className="cursor-pointer font-semibold">{a("Payments awaiting verification")} · {data.checks.length}</summary>
      {data.checks.map(x=><p key={x.id} className="break-words py-2 text-sm">{x.id} · {money(x.amount)} · {new Date(x.expiresAt).toLocaleString(locale)}</p>)}
    </details>
  </section>;
}
