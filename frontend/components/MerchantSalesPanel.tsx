"use client";

import { useEffect, useState } from "react";
import type { MerchantSales } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import { merchantProductTitle } from "@/lib/merchant-content";
import { refreshWhileVisible } from "@/lib/visible-refresh";

function downloadSales(report: MerchantSales) {
  const rows = [
    "Date (Phnom Penh),Delivered orders,Net sales (USD)",
    ...report.days.map(d => [d.date, d.orders, d.netSales.toFixed(2)].join(",")),
    "", "Product,Units,Gross sales (USD)",
    ...report.products.map(p => {
      const title = p.title.replace(/^([\s]*[=+@-])/, "'$1").replaceAll('"', '""');
      return `"${title}",${p.units},${p.grossSales.toFixed(2)}`;
    }),
  ];
  const link = document.createElement("a");
  link.href = URL.createObjectURL(new Blob(["\uFEFF", rows.join("\r\n")], { type: "text/csv;charset=utf-8" }));
  link.download = `sales-${report.days[0].date}-${report.days.at(-1)?.date}.csv`;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

export default function MerchantSalesPanel({ service }: { service: "GrabFood" | "GrabExpress" }) {
  const { t, pick, lang, dateLocale } = useT();
  const { api } = useAuth();
  const [period, setPeriod] = useState(7);
  const [revision, setRevision] = useState(0);
  const [report, setReport] = useState<MerchantSales | null>(null);
  const [error, setError] = useState("");
  useEffect(() => refreshWhileVisible(async signal => {
    try {
      const data = await api.merchantSales(period, signal);
      if (!signal.aborted) { setReport(data); setError(""); }
    } catch (err) { if (!signal.aborted) setError(errorMessage(err, t)); }
  }, 30000), [api, period, revision, t]);

  const days = report?.days ?? [];
  const sales = days.reduce((sum, day) => sum + day.netSales, 0);
  const orders = days.reduce((sum, day) => sum + day.orders, 0);
  const units = report?.products.reduce((sum, item) => sum + item.units, 0) ?? 0;
  const peak = Math.max(...days.map(d => d.netSales), 0.01);
  const dayLabel = (date: string) => new Date(date + "T00:00:00+07:00").toLocaleDateString(dateLocale, { month: "short", day: "numeric", timeZone: "Asia/Phnom_Penh" });
  return <section className="mt-6 space-y-5">
    <div className="flex flex-wrap items-center justify-between gap-4">
      <div>
        <h2 className="text-xl font-bold">{pick("Product sales", "ការលក់ផលិតផល")}</h2>
        <p className="mt-1 text-sm text-muted">{pick("Delivered orders · Phnom Penh time · USD", "ការបញ្ជាទិញដែលបានដឹក · ម៉ោងភ្នំពេញ · USD")}</p>
      </div>
      <div className="flex flex-wrap gap-2">
        {[1, 7, 30].map(n => <button key={n} type="button" aria-pressed={period === n}
          className={`${period === n ? "btn-primary" : "btn-outline"} h-10 text-sm`}
          onClick={() => { if (n !== period) { setPeriod(n); setReport(null); setError(""); } }}>
          {n === 1 ? pick("Today", "ថ្ងៃនេះ") : pick(`Last ${n} days`, `${n} ថ្ងៃចុងក្រោយ`)}
        </button>)}
        <button type="button" className="btn-outline h-10 text-sm" disabled={!report} onClick={() => report && downloadSales(report)}>{pick("Export CSV", "ទាញយក CSV")}</button>
      </div>
    </div>
    {error && <div role="alert">{error} <button className="btn-outline" onClick={() => setRevision(n => n + 1)}>{t("merchant.retry")}</button></div>}
    {!report && !error && <p role="status">{pick("Loading sales…", "កំពុងផ្ទុកការលក់…")}</p>}
    {report && <>
      <dl className="grid grid-cols-2 gap-3 md:grid-cols-4">
        {[[pick("Net sales", "ការលក់សុទ្ធ"), money(sales)], [pick("Orders", "ការបញ្ជាទិញ"), orders],
          [pick("Units sold", "ចំនួនលក់"), units], [pick("Discounts", "បញ្ចុះតម្លៃ"), money(report.discounts)]].map(([label, value], index) =>
          <div key={label} className={`rounded-2xl border border-border p-4 ${index === 0 ? "bg-brand-soft text-brand" : "bg-surface"}`}>
            <dt className="text-sm">{label}</dt><dd className="mt-2 break-all text-xl font-extrabold">{value}</dd>
          </div>)}
      </dl>
      {!orders ? <p className="card p-8 text-center text-muted">{pick("No orders delivered in this period.", "មិនមានការបញ្ជាទិញដែលបានដឹកក្នុងរយៈពេលនេះទេ។")}</p> :
        <div className="grid items-start gap-5 lg:grid-cols-2">
          <figure className="card p-5">
            <figcaption className="font-bold">{pick("Daily net sales", "ការលក់សុទ្ធប្រចាំថ្ងៃ")}</figcaption>
            <p className="mt-1 text-xs text-muted">{pick("After discounts, excluding delivery fees", "ក្រោយបញ្ចុះតម្លៃ ដោយមិនរាប់ថ្លៃដឹក")}</p>
            <div className="mt-5 max-h-96 space-y-3 overflow-auto pr-1">
              {days.slice().reverse().map(d => <div key={d.date} className="flex items-center gap-3 text-sm">
                <span className="w-16 shrink-0">{dayLabel(d.date)}</span>
                <div className="flex-1 rounded-full bg-background"><div className="h-3 rounded-full bg-brand" style={{ width: `${100 * d.netSales / peak}%` }} /></div>
                <strong className="min-w-16 text-right tabular-nums">{money(d.netSales)}</strong>
              </div>)}
            </div>
          </figure>
          <section className="card p-5">
            <h3 className="font-bold">{pick("Best sellers", "លក់ដាច់បំផុត")}</h3>
            <p className="mt-1 text-xs text-muted">{pick("Units and gross sales before discounts", "ចំនួន និងការលក់សរុបមុនបញ្ចុះតម្លៃ")}</p>
            <ol className="mt-3 divide-y divide-border">
              {report.products.slice(0, 10).map((p, index) => <li key={p.listingId} className="flex items-center gap-3 py-3 text-sm">
                <span className="font-semibold text-brand">{index + 1}</span>
                <span className="min-w-0 flex-1 break-words">{merchantProductTitle(p.title, lang, service)}</span>
                <span>× {p.units}</span><strong>{money(p.grossSales)}</strong>
              </li>)}
            </ol>
          </section>
        </div>}
    </>}
  </section>;
}
