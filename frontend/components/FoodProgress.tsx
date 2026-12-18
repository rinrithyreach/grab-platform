"use client";

import type { FoodProgress as Progress } from "@/lib/api";
import { useT } from "@/lib/i18n";
import { useNow } from "@/lib/clock";

export function FoodProgress({ order }: { order: Progress & { status: string; deliveryPin?: string | null; scheduledFor?: string | null } }) {
  const { pick, dateLocale } = useT();
  const now = useNow();
  const time = (date: string) => new Date(date).toLocaleTimeString(dateLocale, {
    hour: "2-digit", minute: "2-digit", timeZone: "Asia/Phnom_Penh",
  });
  if (order.expired) return <p className="mt-2 text-sm text-muted">{pick("Automatically cancelled because the restaurant did not respond.", "បានលុបចោលស្វ័យប្រវត្តិ ព្រោះហាងមិនបានឆ្លើយតប។")}</p>;
  if (!order.estimatedDeliveryAt || !["Pending", "Accepted", "OnTheWay"].includes(order.status)) return null;
  const scheduled = !!order.scheduledFor && Date.parse(order.scheduledFor) > now + 30 * 60_000;
  const eta = order.arrival;
  const late = Date.parse(order.estimatedDeliveryAt) < now;
  return <div className="mt-3 space-y-1 rounded-xl bg-brand-soft p-3 text-sm" role="status">
    {order.status === "Accepted" && <p className="font-bold text-brand">{order.readyAt
      ? pick("Ready for pickup", "រួចរាល់សម្រាប់ការទទួល")
      : scheduled ? pick("Scheduled preparation", "កំណត់ពេលរៀបចំ") : pick("Preparing food", "កំពុងរៀបចំអាហារ")}
      {!order.readyAt && order.estimatedReadyAt && <> · {pick("Ready around", "រួចរាល់ប្រហែល")} {time(order.estimatedReadyAt)}</>}</p>}
    {order.status === "Pending" && !scheduled && <p>{pick("Unanswered orders close automatically after 15 minutes.", "បញ្ជាទិញនឹងត្រូវលុបចោលបើមិនមានការឆ្លើយតបក្នុង ១៥ នាទី។")}</p>}
    <p>{order.collect ? "Estimated collection" : pick("Estimated delivery", "ពេលដឹកប៉ាន់ស្មាន")} · <strong>{time(eta?.at ?? order.estimatedDeliveryAt)}</strong>
      {order.distanceKm != null && " · " + order.distanceKm.toFixed(2) + " km"}</p>
    {eta && <p className="text-xs text-muted">{[
      eta.gps && pick("Live GPS", "ទីតាំងផ្ទាល់"),
      eta.samples > 0 && pick(`${eta.samples} similar deliveries`, `ការដឹកស្រដៀងគ្នា ${eta.samples} ដង`),
      eta.conditions && pick("Reported road conditions", "ស្ថានភាពផ្លូវដែលបានរាយការណ៍"),
      late && pick("Later than planned", "យឺតជាងការគ្រោងទុក"),
    ].filter(Boolean).join(" · ")}</p>}
    {order.deliveryPin && (order.status === "OnTheWay" || (order.collect && order.readyAt)) && <div className="mt-2 border-t border-brand/20 pt-2">
      <p className="font-semibold">PIN · <span className="text-lg tracking-widest">{order.deliveryPin}</span></p>
      <p className="text-xs">{order.collect ? "Show this PIN at the pickup counter." : pick("Give this PIN to the courier only when your food arrives.", "ប្រាប់លេខកូដនេះទៅអ្នកដឹកនៅពេលទទួលអាហារប៉ុណ្ណោះ។")}</p>
    </div>}
  </div>;
}

export function DeliveryPin({ value, onChange }: { value: string; onChange: (pin: string) => void }) {
  const { pick } = useT();
  return <label className="label mt-3 block">{pick("Customer’s six-digit PIN", "លេខកូដ ៦ ខ្ទង់របស់អតិថិជន")}
    <input className="input mt-1 max-w-48 tracking-widest" inputMode="numeric" pattern="[0-9]{6}" autoComplete="off"
      value={value} maxLength={6} onChange={e => onChange(e.target.value.replace(/[^0-9]/g, ""))} />
  </label>;
}

export function DropOffLink({ lat, lng }: { lat?: number | null; lng?: number | null }) {
  const { pick } = useT();
  if (lat == null || lng == null) return null;
  return <a className="text-sm text-brand underline" target="_blank" rel="noopener noreferrer"
    href={"https://www.google.com/maps/search/?api=1&query=" + lat + "," + lng}>{pick("Open delivery point", "បើកទីតាំងដឹកជូន")}</a>;
}
