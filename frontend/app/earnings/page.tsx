"use client";

import { Workspace, useResource } from "@/components/Workspace";
import { useT } from "@/lib/i18n";
import { money } from "@/lib/brand";

type Statement = {
  demo:boolean; balance:number;
  payments:{id:string;amount:number;status:string;createdAt:string;note?:string}[];
  entries:{id:string;orderId:string;gross:number;fee:number;refund:boolean;createdAt:string}[];
};

export default function Earnings() {
  const {pick}=useT();
  return <Workspace roles={["Driver","Merchant"]} title={pick("Earnings & payouts","ចំណូល និងការទូទាត់")}><StatementView/></Workspace>;
}

function StatementView(){
  const {pick,dateLocale}=useT();
  const {data,post,busy,notice}=useResource<Statement>("earnings");
  if (!data) return notice;
  const pending=data.payments.some(p=>p.status==="Pending");
  return <>{notice}
    <section className="card space-y-3 p-6">
      <p className="font-semibold text-muted">{pick("Wallet orders · net balance","ការទូទាត់ដោយកាបូប · សមតុល្យ")} {data.demo && "· Demo"}</p>
      <p className="text-4xl font-extrabold tabular-nums text-brand">{money(data.balance)}</p>
      <p className="text-sm text-muted">{pick("Includes completed partner wallet orders after fees and refunds. Payouts require manual review and transfer.","ចំណូលក្រោយកាត់ថ្លៃសេវា និងប្រាក់សងវិញ។ ត្រូវការការអនុម័ត និងផ្ទេរដោយដៃ។")}</p>
      <button className="btn-primary" disabled={busy||pending||data.balance<=0} onClick={()=>void post("earnings/request")}>
        {pending?pick("Payout pending","កំពុងរង់ចាំ"):pick("Request full balance","ស្នើដកប្រាក់ទាំងអស់")}
      </button>
    </section>
    <section className="card space-y-3 p-5">
      <h2 className="text-lg font-bold">{pick("Payout requests","សំណើដកប្រាក់")}</h2>
      {!data.payments.length && <p className="text-muted">{pick("No requests yet.","មិនទាន់មានសំណើ។")}</p>}
      {data.payments.map(p=><div key={p.id} className="border-t border-border pt-3">
        <strong>{money(p.amount)} · {p.status}</strong> · {new Date(p.createdAt).toLocaleDateString(dateLocale)}<p>{p.note}</p>
      </div>)}
    </section>
    <section className="card space-y-3 p-5">
      <h2 className="text-lg font-bold">{pick("Wallet sales & adjustments","ការលក់ និងការកែប្រែ")}</h2>
      {!data.entries.length && <p className="text-muted">{pick("No completed wallet orders yet.","មិនមានការទូទាត់នៅឡើយ។")}</p>}
      {data.entries.map(e=><div key={e.id} className="flex justify-between gap-3 border-t border-border pt-3">
        <div><p className="font-medium">#{e.orderId.slice(0,8)} · {new Date(e.createdAt).toLocaleDateString(dateLocale)} {e.refund && pick("Refund","សងប្រាក់")}</p>
          <p className="text-sm text-muted">{pick("Gross","សរុប")} {money(e.gross)} · {pick("Commission","កម្រៃជើងសារ")} {money(e.fee)}</p></div>
        <strong>{money(e.gross-e.fee)}</strong>
      </div>)}
    </section>
  </>;
}
