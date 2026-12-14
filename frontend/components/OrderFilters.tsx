"use client";

import { useEffect, useState } from "react";
import { useAuth, errorMessage } from "@/lib/auth";
import { useT } from "@/lib/i18n";
import type { MerchantOrder, MerchantOrderStatus } from "@/lib/api";
import { refreshWhileVisible } from "@/lib/visible-refresh";

const statuses: MerchantOrderStatus[] = ["Pending", "Accepted", "OnTheWay", "Delivered", "Rejected", "Cancelled"];

export function useOrderFeed(merchant: boolean, onPending?: (value: number) => void) {
  const { user, api } = useAuth();
  const { t, pick } = useT();
  const owner = user?.role === (merchant ? "Merchant" : "Customer") ? user.id : null;
  const [filter, setFilter] = useState("");
  const [page, setPage] = useState(1);
  const [revision, setRevision] = useState(0);
  const [state, setState] = useState<{ key: string; data?: Awaited<ReturnType<typeof api.orderHistory>>; error?: string }>();
  const query = `page=${page}&${filter}`;
  const key = `${owner}/${query}`;
  const current = state?.key === key ? state : undefined;
  const data = current?.data;
  useEffect(() => {
    if (!owner) return;
    return refreshWhileVisible(async signal => {
      try {
        const result = await api.orderHistory(query, signal);
        if (!signal.aborted) { setState({ key, data: result }); onPending?.(result.pending); }
      } catch (err) {
        if (!signal.aborted) setState(old => ({ key, data: old?.key === key ? old.data : undefined, error: errorMessage(err, t) }));
      }
    });
  }, [api, key, query, owner, revision, onPending, t]);
  function replace(order: MerchantOrder) {
    setState(old => !old?.data || old.key !== key ? old : { key, data: { ...old.data, orders: old.data.orders.map(o => o.id === order.id ? order : o) } });
    setRevision(n => n + 1);
  }
  const pages = data ? Math.ceil(data.total / data.pageSize) : 0;
  const controls = owner && <div className="my-4 space-y-3">
    <form className="grid grid-cols-2 items-end gap-2 text-sm md:grid-cols-4" onReset={() => { setPage(1); setFilter(""); }}
      onSubmit={e => {
        e.preventDefault();
        const fields = new URLSearchParams();
        new FormData(e.currentTarget).forEach((v,k) => { if (String(v).trim()) fields.set(k,String(v).trim()); });
        setPage(1); setFilter(fields.toString());
      }}>
      <input name="search" maxLength={100} className="input col-span-2" aria-label={pick("Search orders","ស្វែងរកការបញ្ជាទិញ")} placeholder={pick("Order ID, item, store or address","លេខបញ្ជាទិញ ទំនិញ ហាង ឬអាសយដ្ឋាន")} />
      <select className="input col-span-2" name="status" aria-label={pick("Order status","ស្ថានភាព")}>
        <option value="">{pick("All statuses","ស្ថានភាពទាំងអស់")}</option>{statuses.map(s => <option key={s} value={s}>{t(`orders.status.${s}`)}</option>)}
      </select>
      <label>{pick("From","ចាប់ពី")}<input className="input mt-1 min-w-0" type="date" name="from" /></label>
      <label>{pick("Through","រហូតដល់")}<input className="input mt-1 min-w-0" type="date" name="to" /></label>
      <button className="btn-primary">{pick("Filter","ច្រោះ")}</button>
      <button className="btn-outline" type="reset">{pick("Clear","សម្អាត")}</button>
    </form>
    {data && <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
      <span>{data.total} {pick("orders","ការបញ្ជាទិញ")}</span>
      {pages > 1 && <div className="flex items-center gap-3">
        <button className="btn-outline" disabled={data.page <= 1} onClick={() => setPage(data.page-1)}>← {pick("Previous","មុន")}</button>
        <span>{data.page} / {pages}</span>
        <button className="btn-outline" disabled={data.page >= pages} onClick={() => setPage(data.page+1)}>{pick("Next","បន្ទាប់")} →</button>
      </div>}
    </div>}
    {!current && <p role="status">{t("common.loading")}</p>}
    {current?.error && <p role="alert" className="text-red-600">{current.error} <button className="underline" onClick={() => setRevision(n=>n+1)}>{t("merchant.retry")}</button></p>}
  </div>;
  return { controls, orders: data?.orders ?? [], loading: !!owner && !current, error: !!current?.error, replace, refresh: () => setRevision(n => n+1), filtered: !!filter };
}
