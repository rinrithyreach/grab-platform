"use client";

import { useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import { refreshWhileVisible } from "@/lib/visible-refresh";
import BackButton from "./BackButton";

export function Workspace({ title, roles, children }: { title:string; roles:string[]; children:ReactNode }) {
  const { user,ready } = useAuth();
  const { t,pick } = useT();
  return <div className="mx-auto max-w-4xl space-y-5 px-4 py-8">
    <BackButton href={user?.role==="Merchant"?"/merchant":user?.role==="Driver"?"/driver":"/profile"}/>
    <h1 className="text-3xl font-bold">{title}</h1>
    {!ready?t("common.loading"):!user?<Link className="btn-primary" href="/login">{t("nav.login")}</Link>
      :!roles.includes(user.role)?<p>{pick("Unavailable for this account.","គណនីនេះមិនអាចប្រើបានទេ។")}</p>
      :<div className="space-y-5" key={user.id}>{children}</div>}
  </div>;
}

export function useResource<T>(path:string,interval=15000) {
  const { api,user } = useAuth();
  const { t } = useT();
  const key = user?.id+"/"+path;
  const [result,set] = useState<{key:string; data?:T; error?:string}>();
  const [revision,refresh]=useState(0);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState("");
  useEffect(()=>{
    if (!user || !path) return;
    return refreshWhileVisible(async signal=>{
      try { const data=await api.read<T>(path,signal); if (!signal.aborted) set({key,data}); }
      catch(e) { if(!signal.aborted) set({key,error:errorMessage(e,t)}); }
    },interval);
  },[api,user,path,key,interval,t,revision]);
  async function post(url:string,body?:unknown){
    if(busy) return false;
    setBusy(true);setError("");
    try { await api.post(url,body); refresh(n=>n+1); return true; }
    catch(e){ setError(errorMessage(e,t)); return false; }
    finally { setBusy(false); }
  }
  const current=result?.key===key?result:undefined;
  const notice=error||current?.error;
  return { data:current?.data, post, busy, notice:notice?<p role="alert" className="my-3 text-sm text-red-600">{notice}</p>:
    path && !current?<p role="status">{t("common.loading")}</p>:null };
}
