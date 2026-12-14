"use client";

import Link from "next/link";
import { Workspace,useResource } from "@/components/Workspace";
import { useT } from "@/lib/i18n";

export default function Rewards() {
  const {pick}=useT();
  return <Workspace roles={["Customer"]} title={pick("Rewards & referrals","រង្វាន់ និងការណែនាំ")}><Membership/></Workspace>;
}

function Membership(){
  const {pick}=useT();
  const {data,post,busy,notice}=useResource<{code:string;points:number;canRefer:boolean;referrals:number}>("rewards");
  if(!data) return notice;
  return <>{notice}
    <section className="card space-y-4 p-6">
      <p className="text-4xl font-extrabold text-brand">{data.points} {pick("points","ពិន្ទុ")}</p>
      <progress className="h-3 w-full accent-brand" max={100} value={Math.min(100,Math.max(0,data.points))}/>
      <p>{pick("Earn 1 point per whole dollar of products on delivered partner orders. Use 100 points for $1 off at checkout. Refunds reverse points.","ទទួល ១ ពិន្ទុរាល់ ១ ដុល្លារ សម្រាប់ទំនិញដែលបានប្រគល់។ ១០០ ពិន្ទុ បញ្ចុះ ១ ដុល្លារ។ ការសងប្រាក់នឹងដកពិន្ទុ។")}</p>
      <Link className="btn-primary" href="/food">GrabFood →</Link>
    </section>
    <section className="card space-y-3 p-6">
      <h2 className="text-lg font-bold">{pick("Your invitation code","លេខកូដអញ្ជើញរបស់អ្នក")}</h2>
      <code className="inline-block select-all rounded-xl bg-brand-soft px-4 py-3 text-lg font-bold tracking-wider">{data.code}</code>
      <p>{pick("Share this code with a new customer. You both get 25 points when their first eligible order is delivered.","ចែករំលែកកូដនេះ។ អ្នកទាំងពីរនឹងទទួលបាន ២៥ ពិន្ទុពេលបញ្ជាទិញលើកដំបូងបានប្រគល់។")}</p>
      <p className="text-sm text-muted">{pick("Successful referrals","ការណែនាំជោគជ័យ")} · {data.referrals}</p>
    </section>
    {data.canRefer && <form className="card space-y-3 p-5" onSubmit={e=>{e.preventDefault();void post("rewards/invite",{code:new FormData(e.currentTarget).get("code")});}}>
      <label className="label">{pick("Have a friend's code? Enter it before your first order.","មានលេខកូដមិត្តភក្តិ? បញ្ចូលមុនបញ្ជាទិញលើកដំបូង។")}
        <input name="code" className="input mt-2 uppercase" required minLength={12} maxLength={12}/></label>
      <button disabled={busy} className="btn-primary">{pick("Apply code","ប្រើកូដ")}</button>
    </form>}
  </>;
}
