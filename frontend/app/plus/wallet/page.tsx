"use client";

import { useAuth } from "@/lib/auth";
import Link from "next/link";
import { useState } from "react";
import { Card, grid, QR, row, Scan, stamp, usd, useFeed, useTask } from "@/components/Plus";

type Benefits = {
  balance: number;
  demo: boolean;
  unlimitedUntil?: string;
  gifts: { id: string; message: string; amount: number }[];
};

export default function Benefits() {
  const { user } = useAuth();
  const { api, run, message, busy } = useTask();
  const { data, status, refresh } = useFeed<Benefits>("benefits");
  const [target, setTarget] = useState("");
  const [gift, setGift] = useState(false);
  const [amount, setAmount] = useState("5");
  const [note, setNote] = useState("");
  function pay(action: string, recipient?: string) {
    void run(async () => {
      const result = await api.post<{ balance: number }>("plus/pay", {
        action,
        target: recipient,
        amount: recipient && action !== "redeem" ? Number(amount) : 0,
        message: action === "gift" ? note : "",
      });
      refresh();
      setTarget("");
      setNote("");
      return "Saved · demo balance " + usd(result.balance);
    });
  }
  if (!data) return status;
  if (!data.demo) return <p>Transfers, memberships and gift cards are available in demo mode only.</p>;
  return (
    <div className="space-y-4">
      {status}
      {message}
      <div className={grid}>
        <Card title={"Demo wallet · " + usd(data.balance)}>
          <Link href="/wallet" className="font-medium text-brand">
            Top up or check transactions →
          </Link>
          <h3 className="font-bold">Receive credits</h3>
          {user && <QR value={"grab-wallet:" + user.id} />}
          <p className="break-all font-mono text-xs">{user?.id}</p>
          <h3 className="font-bold">GrabUnlimited</h3>
          <p>
            Free delivery and 5% off merchandise on eligible single-store partner orders for one month. No automatic
            renewal.
          </p>
          <p>Active until {data.unlimitedUntil ? stamp(data.unlimitedUntil) : "—"}</p>
          <button className="btn-primary" disabled={busy} onClick={() => pay("unlimited")}>
            Activate for $4.99
          </button>
        </Card>
        <Card title="Send credits">
          <Scan prefix="grab-wallet:" onRead={setTarget} />
          <form
            className="space-y-4"
            onSubmit={(e) => {
              e.preventDefault();
              pay(gift ? "gift" : "transfer", target.trim());
            }}
          >
            <label className="label">
              Recipient account ID
              <input className="input" required value={target} onChange={(e) => setTarget(e.target.value)} />
            </label>
            <label className="label">
              Amount · USD
              <input
                className="input"
                type="number"
                min=".01"
                max="200"
                step=".01"
                required
                value={amount}
                onChange={(e) => setAmount(e.target.value)}
              />
            </label>
            <label className="block">
              <input type="checkbox" checked={gift} onChange={(e) => setGift(e.target.checked)} /> Send as a gift
              card
            </label>
            {gift && (
              <label className="label">
                Gift message
                <input maxLength={140} className="input" value={note} onChange={(e) => setNote(e.target.value)} />
              </label>
            )}
            <button className="btn-primary" disabled={busy || !target.trim()}>
              Send {gift ? "gift · " : ""}
              {usd(+amount)}
            </button>
          </form>
          <h3 className="font-bold">Gift inbox</h3>
          {!data.gifts.length && <p>No unused gifts.</p>}
          {data.gifts.map((g) => (
            <div key={g.id} className={row}>
              <span>{g.message}</span>
              <button className="btn-outline" disabled={busy} onClick={() => pay("redeem", g.id)}>
                Redeem {usd(g.amount)}
              </button>
            </div>
          ))}
        </Card>
      </div>
    </div>
  );
}
