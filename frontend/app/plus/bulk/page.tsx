"use client";

import Link from "next/link";
import { useState } from "react";
import { PLACES } from "@/lib/places";
import { parseParcels, sampleCSV } from "@/lib/parcel-csv";
import { Card, grid, usd, useTask } from "@/components/Plus";
import type { ParcelRequest } from "@/lib/api";

type Row = { body: ParcelRequest; fare: number; id?: string };
export default function Bulk() {
  const { api, busy, run, message } = useTask();
  const [rows, setRows] = useState<Row[]>([]);
  const [checked, agree] = useState(false);
  const started = rows.some((r) => r.id);
  const remaining = rows.filter((r) => !r.id);
  return (
    <div className={grid}>
      <Card title="One pickup · up to eight bookings">
        <p>
          Instant motorcycle deliveries for parcels up to 10 kg. Each row gets its own driver request, PIN and cash fare.
        </p>
        <a
          className="font-semibold text-brand"
          href={"data:text/csv;charset=utf-8," + encodeURIComponent(sampleCSV)}
          download="recipients.csv"
        >
          Download CSV template ↓
        </a>
        <form
          onChange={() => {
            setRows([]);
            agree(false);
          }}
          onSubmit={(e) => {
            e.preventDefault();
            const fields = new FormData(e.currentTarget);
            void run(async () => {
              const file = fields.get("csv") as File;
              if (file.size > 64000) throw Error("Upload a CSV smaller than 64 KB.");
              const point = PLACES[Number(fields.get("point"))];
              const bodies = parseParcels(await file.text(), {
                pickupName: String(fields.get("name")),
                pickupPhone: String(fields.get("phone")),
                pickupAddress: point.name,
                pickupLatitude: point.lat,
                pickupLongitude: point.lng,
              });
              const results: Row[] = [];
              for (const body of bodies) results.push({ body, fare: (await api.quoteParcel(body)).totalFare });
              setRows(results);
            });
          }}
        >
          <fieldset className="space-y-3" disabled={busy || started}>
            <label className="label">
              Sender
              <input className="input" name="name" required minLength={2} />
            </label>
            <label className="label">
              Phone
              <input type="tel" className="input" name="phone" required />
            </label>
            <label className="label">
              Pickup
              <select className="input" name="point">
                {PLACES.map((p, i) => (
                  <option key={i} value={i}>
                    {p.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="label">
              Recipients
              <input type="file" name="csv" className="input" accept=".csv" required />
            </label>
            <button className="btn-outline">Preview fares</button>
          </fieldset>
        </form>
      </Card>
      <Card title="Review parcels">
        {message}
        {!rows.length && <p>Choose a CSV file to review each recipient and fare.</p>}
        {rows.map(({ body, fare, id }, i) => (
          <div key={i} className="border-b border-border pb-3">
            <strong>
              {body.stops[0].recipientName} · {usd(fare)}
            </strong>
            <p>{body.stops[0].address}</p>
            {id && <p className="text-brand">Booked · {id.slice(0, 8)}</p>}
          </div>
        ))}
        {!!remaining.length && (
          <>
            <label className="block">
              <input type="checkbox" checked={checked} onChange={(e) => agree(e.target.checked)} /> I confirm these
              parcels contain no prohibited items.
            </label>
            <button
              className="btn-primary"
              disabled={busy || !checked}
              onClick={() =>
                run(async () => {
                  for (const r of remaining) {
                    const result = await api.bookParcel({ ...r.body, prohibitedItemsAcknowledged: true });
                    setRows((list) => list.map((item) => (item === r ? { ...item, id: result.id } : item)));
                  }
                  return "All parcels booked.";
                })
              }
            >
              Book {remaining.length} · {usd(remaining.reduce((n, x) => n + x.fare, 0))}
            </button>
            <p className="text-sm text-muted">
              Bookings run in order. If one fails, earlier receipts stay valid. Retry here to skip completed rows.
            </p>
          </>
        )}
        <Link className="block text-brand" href="/deliveries">
          See deliveries & PINs →
        </Link>
      </Card>
    </div>
  );
}
