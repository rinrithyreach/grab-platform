"use client";

import { useAuth } from "@/lib/auth";
import { useState } from "react";
import { Card, grid, usd, useTask, useFeed } from "@/components/Plus";

type Claim = { stopId: string; status: string; reason: string; amount: number; reply?: string };

function Review({ claim, refresh }: { claim: Claim; refresh: () => void }) {
  const { api, busy, message, run } = useTask();
  const [url, setUrl] = useState("");
  const path = "plus/claims/" + claim.stopId;
  return (
    <>
      <button
        className="btn-outline"
        disabled={busy}
        onClick={() => run(async () => setUrl((await api.read<{ url: string }>(path)).url))}
      >
        View evidence
      </button>
      {/* eslint-disable-next-line @next/next/no-img-element */}
      {url && <img src={url} alt="Damage evidence" className="max-h-72 rounded-xl" />}
      {claim.status === "Pending" && (
        <form
          className="space-y-3"
          onSubmit={(e) => {
            e.preventDefault();
            const body = Object.fromEntries(new FormData(e.currentTarget));
            void run(async () => {
              await api.post(path + "/decision", body);
              refresh();
              return "Decision saved.";
            });
          }}
        >
          <label className="label">
            Decision
            <select className="input" name="action" required defaultValue="">
              <option value="" disabled>
                Choose…
              </option>
              <option>Approved</option>
              <option>Rejected</option>
            </select>
          </label>
          <label className="label">
            Reason
            <input className="input" name="reason" minLength={3} maxLength={300} required />
          </label>
          <button className="btn-primary" disabled={busy}>
            Record decision
          </button>
        </form>
      )}
      {message}
    </>
  );
}

export default function Claims() {
  const { user } = useAuth();
  const { data, status, refresh } = useFeed<Claim[]>("claims");
  return (
    <div className={grid}>
      {status}
      {data?.length === 0 && <p>No damage claims.</p>}
      {data?.map((c) => (
        <Card key={c.stopId} title={"Parcel " + c.stopId.slice(0, 8) + " · " + usd(c.amount)}>
          <p className="font-bold text-brand">{c.status}</p>
          <p>{c.reason}</p>
          <p>{c.reply}</p>
          {user?.role === "Admin" && <Review claim={c} refresh={refresh} />}
        </Card>
      ))}
    </div>
  );
}
