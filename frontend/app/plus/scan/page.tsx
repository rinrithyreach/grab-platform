"use client";

import Link from "next/link";
import { useState } from "react";
import { Card, Scan, stamp, useTask } from "@/components/Plus";

export default function ScanPage() {
  const [id, select] = useState("");
  const { api, busy, run, message } = useTask();
  return (
    <Card title="Record a handoff">
      <p>
        Scan the sender’s parcel label before confirming pickup, then scan again at the corresponding drop-off.
        Complete the usual PIN and cash checks in Parcel requests.
      </p>
      <Scan prefix="grab-stop:" onRead={select} />
      {id && <p>Label · {id.slice(0, 8)}</p>}
      <button
        disabled={busy || !id}
        className="btn-primary"
        onClick={() =>
          run(async () => {
            const s = await api.post<{ pickupScan: string; dropScan: string }>("plus/scan/" + id);
            select("");
            return (s.dropScan ? "Drop-off" : "Pickup") + " scanned · " + stamp(s.dropScan || s.pickupScan);
          })
        }
      >
        Confirm scan
      </button>
      {message}
      <p>
        <Link className="text-brand" href="/merchant">
          Return to parcel requests →
        </Link>
      </p>
    </Card>
  );
}
