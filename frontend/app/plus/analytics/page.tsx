"use client";

import { Card, grid, useFeed } from "@/components/Plus";
type Stats = {
  prior: number;
  retained: number;
  buyers: number;
  repeat: number;
  views: number;
  carts: number;
  converted: number;
  abandoned: number;
  date: string;
  forecast: { lat: number; lng: number; kind: string; hour: number; samples: number; expected: number }[];
};
function rate(n: number, total: number) {
  return total ? Math.round((n * 100) / total) + "%" : "—";
}
export default function Analytics() {
  const { data: s, status, refresh } = useFeed<Stats>("insights");
  if (!s) return status;
  return (
    <div className="space-y-5">
      {status}
      <div className={grid}>
        <Card title="Retention · 30 days">
          <p className="text-4xl font-bold text-brand">{rate(s.retained, s.prior)}</p>
          <p>
            {s.retained} of {s.prior} customers with delivered orders in the preceding 30 days returned this period.
          </p>
          <p>
            {s.repeat} of {s.buyers} buyers ordered at least twice this period.
          </p>
        </Card>
        <Card title="Cart conversion · 30 days">
          <p className="text-4xl font-bold text-brand">{rate(s.converted, s.carts)}</p>
          <p>
            {s.views} signed-in product views · {s.carts} distinct customer and item pairs added
          </p>
          <p>
            {s.converted} checked out · {s.abandoned} without a subsequent active order
          </p>
        </Card>
      </div>
      <Card title={"Demand forecast · " + s.date}>
        <p className="text-muted">
          Phnom Penh time. Estimates weight recent weeks more heavily, using eight matching weekdays and roughly 1
          km pickup areas.
        </p>
        {s.forecast.length === 0 && <p>No matching history yet.</p>}
        {s.forecast.map((p, i) => (
          <div key={i}>
            <div className="flex flex-wrap justify-between gap-2 text-sm">
              <strong>
                {p.kind} · {String(p.hour).padStart(2, "0")}:00 · {p.lat}, {p.lng}
              </strong>
              <span>
                {p.samples} past · {p.expected} expected
              </span>
            </div>
            <div className="mt-2 h-2 rounded-full bg-brand-soft">
              <div
                className="h-full rounded-full bg-brand"
                style={{ width: (p.expected / s.forecast[0].expected) * 100 + "%" }}
              />
            </div>
          </div>
        ))}
        <button className="btn-outline" onClick={refresh}>
          Refresh report
        </button>
      </Card>
    </div>
  );
}
