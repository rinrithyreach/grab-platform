"use client";

import { useState } from "react";
import Link from "next/link";
import { QR, Share, stamp, useTask } from "./Plus";
import type { ParcelDelivery } from "@/lib/api";

export function LabelTools({
  stop,
  courier,
  status,
}: {
  stop: ParcelDelivery["stops"][number];
  courier: boolean;
  status: string;
}) {
  const { run, api, busy, message } = useTask();
  const [show, setShow] = useState(false);
  return (
    <div className="my-3 space-y-2">
      {stop.windowStart && stop.windowEnd && (
        <p className="font-semibold">
          Requested · {stamp(stop.windowStart)} – {stamp(stop.windowEnd)}
        </p>
      )}
      {stop.pickupScan && <p>Pickup scan · {stamp(stop.pickupScan)}</p>}
      {stop.dropScan && <p>Drop-off scan · {stamp(stop.dropScan)}</p>}
      {courier ? (
        <Link href="/plus/scan" className="font-medium text-brand">
          Scan parcel label →
        </Link>
      ) : (
        status !== "Cancelled" && (
          <>
            <Share kind="parcel" id={stop.id} />
            <button className="font-semibold text-brand" type="button" onClick={() => setShow(!show)}>
              {show ? "Hide" : "Show"} QR label · {stop.id.slice(0, 8)}
            </button>
            {show && <QR value={"grab-stop:" + stop.id} />}
            {["Delivered", "Returned"].includes(stop.status) && (
              <details>
                <summary className="cursor-pointer font-semibold">Report damage</summary>
                <form
                  className="my-3 space-y-2"
                  onSubmit={(e) => {
                    e.preventDefault();
                    const body = new FormData(e.currentTarget);
                    void run(async () => {
                      await api.post("plus/claims/" + stop.id, body);
                      return "Submitted for review.";
                    });
                  }}
                >
                  <p>Demo compensation limits · Basic $25, Standard $100, Premium $200</p>
                  <label className="label">
                    Damage
                    <input name="reason" className="input" minLength={3} maxLength={500} required />
                  </label>
                  <label className="label">
                    Amount · USD
                    <input name="amount" type="number" min=".01" max="200" step=".01" className="input" required />
                  </label>
                  <label className="label">
                    Evidence · JPEG up to 1 MB
                    <input name="photo" type="file" accept="image/jpeg" className="input" required />
                  </label>
                  <button disabled={busy} className="btn-outline">
                    Submit claim
                  </button>
                  {message}
                </form>
                <Link href="/plus/claims" className="font-medium text-brand">
                  View claims →
                </Link>
              </details>
            )}
          </>
        )
      )}
    </div>
  );
}
