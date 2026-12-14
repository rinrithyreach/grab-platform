"use client";

import { useEffect,useRef,useState } from "react";
import { Workspace,useResource } from "@/components/Workspace";
import { useAuth,errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";

type Post={id:number;mine:boolean;role:string;text:string;createdAt:string};
type Thread={id:string;title:string;updated:string};

export default function Messages(){
  const {pick}=useT();
  return <Workspace title={pick("Messages & alerts","សារ និងការជូនដំណឹង")} roles={["Customer","Driver","Merchant"]}>
    <Alerts/><Threads/>
  </Workspace>;
}

function Alerts(){
  const {api,user}=useAuth();
  const {pick,t}=useT();
  const [enabled,setEnabled]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState("");
  useEffect(()=>{
    if ("serviceWorker" in navigator) navigator.serviceWorker.getRegistration("/").then(async worker=>{
      const sub=await worker?.pushManager?.getSubscription();
      setEnabled(!!sub && localStorage.getItem("alerts-owner")===user?.id);
    }).catch(()=>{});
  },[user]);
  async function toggle(){
    setBusy(true); setError("");
    try {
      if (!window.isSecureContext || !("serviceWorker" in navigator) || !("PushManager" in window) || !("Notification" in window))
        throw Error(pick("Use a supported browser on HTTPS or localhost.","សូមប្រើ HTTPS ឬ localhost។"));
      if (!enabled && await Notification.requestPermission()!=="granted") throw Error(pick("Allow notifications in the browser settings.","សូមអនុញ្ញាតការជូនដំណឹង។"));
      await navigator.serviceWorker.register("/booking-alerts.js");
      const sw=await navigator.serviceWorker.ready;
      const existing=await sw.pushManager.getSubscription();
      if (enabled) {
        if (existing) {
          await api.post("push",{endpoint:existing.endpoint});
          await existing.unsubscribe();
        }
        localStorage.removeItem("alerts-owner"); localStorage.removeItem("alerts-endpoint"); setEnabled(false);
      } else {
        const {key}=await api.read<{key?:string}>("push/key");
        if(!key) throw Error(pick("Push is not configured on this server.","ម៉ាស៊ីនមេមិនទាន់បានកំណត់ការជូនដំណឹង។"));
        if(existing) await existing.unsubscribe();
        const bytes=Uint8Array.from(atob(key.replace(/-/g,"+").replace(/_/g,"/")),c=>c.charCodeAt(0));
        const sub=await sw.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:bytes});
        const device=sub.toJSON();
        await api.post("push",{endpoint:sub.endpoint,key:device.keys?.p256dh,auth:device.keys?.auth});
        localStorage.setItem("alerts-owner",user!.id); localStorage.setItem("alerts-endpoint",sub.endpoint); setEnabled(true);
      }
    } catch(e){setError(errorMessage(e,t));}
    finally {setBusy(false);}
  }
  return <div className="card flex flex-wrap items-center justify-between gap-3 p-4">
    <p className="max-w-md text-sm">{pick("Get booking and chat notifications on this device, even with the tab closed.","ទទួលសារ និងការជូនដំណឹងនៅលើឧបករណ៍នេះ។")}</p>
    <button className="btn-outline" disabled={busy} onClick={toggle}>{enabled?pick("Disable push","បិទការជូនដំណឹង"):pick("Enable push","បើកការជូនដំណឹង")}</button>
    {error && <p className="w-full text-sm text-red-600" role="alert">{error}</p>}
  </div>;
}

function Threads(){
  const {data,notice}=useResource<Thread[]>("chat",5000);
  const [selected,setSelected]=useState(()=>typeof window==="undefined" ? "" : window.location.hash.slice(1));
  const {pick}=useT();
  const current=data?.find(x=>x.id===selected)??data?.[0];
  if(!data?.length) return notice??<p className="card p-6">{pick("No active conversations. Chat opens for signed-in orders and assigned rides or parcels.","មិនទាន់មានសារទេ។ ការសន្ទនាចាប់ផ្តើមពេលមានការបញ្ជាទិញ ឬទទួលការងារ។")}</p>;
  return <section className="grid gap-4 md:grid-cols-[15rem_1fr]">
    <div className="flex gap-2 overflow-x-auto md:flex-col">{data.map(row=>
      <button key={row.id} onClick={()=>setSelected(row.id)} className={`min-w-40 rounded-xl border p-3 text-left ${current?.id===row.id?"border-brand bg-brand-soft":"border-border"}`}>
        <span className="line-clamp-2 font-semibold">{row.title}</span><span className="text-xs text-muted">#{row.id.slice(0,8)}</span>
      </button>)}</div>
    {current && <Room key={current.id} thread={current}/>}
  </section>;
}

function Room({thread}:{thread:Thread}){
  const path="chat/"+thread.id;
  const {data,post,notice,busy}=useResource<Post[]>(path,2000);
  const {pick,dateLocale}=useT();
  const pane=useRef<HTMLDivElement>(null);
  const latest=data?.at(-1)?.id;
  useEffect(()=>{if(pane.current) pane.current.scrollTop=pane.current.scrollHeight;},[latest]);
  return <section className="card min-w-0 space-y-3 p-4">
    <h2 className="font-bold">{thread.title}</h2>
    <p className="text-xs text-muted">{pick("Shared with the customer and assigned partners. Chat closes when the job ends.","អតិថិជន និងដៃគូដែលទទួលការងារអាចមើលសារនេះបាន។")}</p>
    <div className="h-80 space-y-3 overflow-y-auto py-3" role="log" ref={pane}>
      {data?.map(p=><div key={p.id} className={`w-fit max-w-[88%] rounded-2xl p-3 ${p.mine?"ml-auto bg-brand-soft":"border border-border"}`}>
        <p className="text-xs font-semibold text-muted">{p.role} · {new Date(p.createdAt).toLocaleTimeString(dateLocale,{hour:"2-digit",minute:"2-digit"})}</p>
        <p className="whitespace-pre-wrap break-words">{p.text}</p>
      </div>)}
    </div>
    {notice}
    <form className="flex gap-2" onSubmit={async e=>{
      e.preventDefault(); const form=e.currentTarget;
      const text=String(new FormData(form).get("text")).trim();
      if(text && await post(path,{text})) form.reset();
    }}>
      <input className="input min-w-0 flex-1" name="text" required maxLength={600} disabled={busy} placeholder={pick("Write a message","សរសេរសារ")}/>
      <button className="btn-primary" disabled={busy}>{pick("Send","ផ្ញើ")}</button>
    </form>
  </section>;
}
