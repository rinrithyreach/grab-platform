"use client";

import { useT } from "@/lib/i18n";
import type { ProductAddOn } from "@/lib/api";
import { useResource } from "./Workspace";

export type OptionDraft = Omit<ProductAddOn, "price"> & { price: string };

export function AddOnEditor({ items, change }: { items: OptionDraft[]; change: (items: OptionDraft[]) => void }) {
  const { pick } = useT();
  function update(i: number, patch: Partial<OptionDraft>) {
    change(items.map((item, index) => i === index ? { ...item, ...patch } : item));
  }
  return <fieldset className="space-y-3 rounded-xl border border-border p-3">
    <legend className="px-1 font-semibold">{pick("Optional add-ons", "ជម្រើសបន្ថែម")}</legend>
    <p className="text-xs text-muted">{pick("Use the same group for options like sugar levels. Leave the group blank for extras customers can combine.", "ដាក់ក្រុមដូចគ្នាសម្រាប់ជម្រើសដូចជាកម្រិតស្ករ។ ទុកទទេបើអាចជ្រើសច្រើន។")}</p>
    {items.map((item, i) => <div key={i} className="grid grid-cols-2 gap-2 border-t border-border pt-3">
      <label className="label">{pick("Name", "ឈ្មោះ")}<input className="input" value={item.name} required maxLength={36} onChange={e => update(i, { name: e.target.value })} /></label>
      <label className="label">{pick("Extra USD", "តម្លៃបន្ថែម USD")}<input className="input" type="number" min="0" max="1000" step="0.01" required value={item.price} onChange={e => update(i, { price: e.target.value })} /></label>
      <label className="label">{pick("Group", "ក្រុម")}<input className="input" maxLength={24} value={item.group ?? ""} onChange={e => update(i, { group: e.target.value })} /></label>
      <button type="button" className="text-sm text-red-600" onClick={() => change(items.filter((_, index) => index !== i))}>{pick("Remove", "លុប")}</button>
    </div>)}
    <button type="button" className="btn-outline text-sm" disabled={items.length >= 12}
      onClick={() => change([...items, { id: "00000000-0000-0000-0000-000000000000", name: "", price: "0" }])}>{pick("+ Add option", "+ បន្ថែមជម្រើស")}</button>
  </fieldset>;
}

type Movement = { id: number; title: string; variant?: string; before: number | null; after: number | null; reason: string; createdAt: string };
type Forecast = { id: string; choice: string | null; title: string; variant: string | null; stock: number;
  sold: number; daysLeft: number | null; nextWeek: number; restock: number };

export function InventoryReport() {
  const { pick, lang } = useT();
  const { data, notice } = useResource<{ restocked: number; recent: Movement[]; forecast?: Forecast[] }>("merchants/inventory");
  const labels: Record<string, string> = { Opening: "ស្តុកដើម", Restocked: "បន្ថែមស្តុក", Adjusted: "កែស្តុក", Released: "ស្តារស្តុក", Reserved: "បានកក់", Stopped: "ឈប់តាមដាន" };
  return <>
  <section className="card mt-5 space-y-3 p-4">
    <h3 className="font-bold">{pick("Restock forecast", "ការព្យាករណ៍ការបន្ថែមស្តុក")}</h3>
    <p className="text-sm text-muted">{pick("Based on the last 30 days of delivered sales, excluding refunds. Suggested quantities cover 7 days plus your low-stock threshold.",
      "គណនាតាមការលក់ដែលបានដឹករួចក្នុង ៣០ ថ្ងៃចុងក្រោយ ដោយដកការសងប្រាក់។ បរិមាណណែនាំគ្រប់សម្រាប់ ៧ ថ្ងៃ បូកកម្រិតស្តុកទាប។")}</p>
    {notice}
    {data?.forecast?.length === 0 && <p className="text-sm">{pick("Set stock on a published listing to see estimates.", "កំណត់ស្តុកលើទំនិញដែលបានផ្សាយដើម្បីមើលការព្យាករណ៍។")}</p>}
    {!!data?.forecast?.length && <div className="max-h-80 overflow-auto">
      <table className="w-full text-right text-sm tabular-nums">
        <thead className="sticky top-0 bg-background text-xs text-muted"><tr>
          <th className="p-2 text-left">{pick("Product", "ទំនិញ")}</th>
          <th className="p-2">{pick("In stock", "នៅសល់")}</th>
          <th className="p-2">{pick("Sold · 30d", "លក់ ៣០ថ្ងៃ")}</th>
          <th className="p-2">{pick("Next 7d", "៧ថ្ងៃបន្ទាប់")}</th>
          <th className="p-2">{pick("Days left", "ថ្ងៃនៅសល់")}</th>
          <th className="p-2">{pick("Restock", "បន្ថែម")}</th>
        </tr></thead>
        <tbody>{data.forecast.map(p => <tr key={p.choice ?? p.id} className="border-t border-border">
          <th scope="row" className="min-w-32 p-2 text-left font-medium">{p.title}{p.variant && " · " + p.variant}</th>
          <td className="p-2">{p.stock}</td><td className="p-2">{p.sold}</td><td className="p-2">{p.nextWeek}</td>
          <td className="p-2">{p.daysLeft ?? "—"}</td>
          <td className="p-2">{p.restock > 0 ? <strong className="rounded-lg bg-brand-soft p-1 text-brand">+{p.restock}</strong> : "0"}</td>
        </tr>)}</tbody>
      </table>
    </div>}
  </section>
  <details className="card mt-5 p-4">
    <summary className="cursor-pointer font-semibold">{pick("Stock history", "ប្រវត្តិស្តុក")}
      {data && <span className="ml-2 text-sm font-normal text-muted">{pick(data.restocked + " units restocked in 30 days", "បន្ថែម " + data.restocked + " ក្នុង ៣០ ថ្ងៃ")}</span>}
    </summary>
    {data && !data.recent.length && <p className="mt-3 text-sm text-muted">{pick("Stock changes will appear here.", "ការផ្លាស់ប្តូរស្តុកនឹងបង្ហាញនៅទីនេះ។")}</p>}
    <ol className="mt-2 max-h-80 divide-y divide-border overflow-y-auto">{data?.recent.map(row => <li key={row.id} className="flex items-center justify-between gap-3 py-3 text-sm">
      <div className="min-w-0 break-words"><strong>{row.title}{row.variant && " · " + row.variant}</strong>
        <p className="text-xs text-muted">{pick(row.reason, labels[row.reason] ?? row.reason)} · {new Date(row.createdAt).toLocaleString(lang === "en" ? "en-GB" : "km-KH")}</p>
      </div>
      <span className="shrink-0 font-semibold tabular-nums">{row.before ?? "—"} → {row.after ?? "—"}</span>
    </li>)}</ol>
  </details></>;
}
