"use client";

import { type FormEvent } from "react";
import { Card, grid, row, stamp, usd, useFeed, useTask } from "@/components/Plus";

type Ingredient = {
  id: string;
  name: string;
  stock: number;
  supplier: string;
  unitCost: number;
  threshold: number;
};
type Kitchen = {
  kitchenLimit: number;
  branches: { id: string; name: string; address: string; open: boolean; sales: number }[];
  ingredients: Ingredient[];
  listings: { id: string; title: string }[];
  recipes: { listingId: string; ingredientId: string; units: number }[];
  supplies: { id: string; ingredientId: string; units: number; createdAt: string }[];
  expenses: { id: string; name: string; amount: number }[];
  revenue: number;
  cost: number;
  commission: number;
  other: number;
  profit: number;
};

function Field({
  label,
  name,
  type = "text",
  initial,
  min = 0,
  step = 1,
}: {
  label: string;
  name: string;
  type?: string;
  initial?: number;
  min?: number;
  step?: number;
}) {
  return (
    <label className="label">
      {label}
      <input name={name} type={type} min={min} step={step} required defaultValue={initial} className="input" />
    </label>
  );
}

export default function Restaurant() {
  const { api, run, busy, message } = useTask();
  const { data: d, refresh, status } = useFeed<Kitchen>("kitchen");
  if (!d) return status;
  function send(action: string, fields: Record<string, unknown>, form?: HTMLFormElement) {
    void run(async () => {
      await api.post("plus/kitchen", { action, ...fields });
      refresh();
      if (action !== "capacity") form?.reset();
      return "Saved.";
    });
  }
  function submit(action: string) {
    return (e: FormEvent<HTMLFormElement>) => {
      e.preventDefault();
      const values = Object.fromEntries(
        [...new FormData(e.currentTarget)].map(([k, v]) => [
          k,
          ["units", "batch", "cost", "threshold"].includes(k) ? Number(v) : v,
        ]),
      );
      send(action, values, e.currentTarget);
    };
  }
  const ingredient = (id: string) => d.ingredients.find((i) => i.id === id);
  return (
    <div className="space-y-5">
      <div className="sticky top-20 z-10">
        {message}
        {status}
      </div>
      <Card title="Profit & loss · last 30 days">
        <div className="grid grid-cols-2 gap-4 sm:grid-cols-5">
          {Object.entries({
            "Net sales": d.revenue,
            Ingredients: d.cost,
            Commission: d.commission,
            Expenses: d.other,
            Profit: d.profit,
          }).map(([label, value]) => (
            <div key={label}>
              <p className="text-sm text-muted">{label}</p>
              <strong className="text-2xl tabular-nums">{usd(value)}</strong>
            </div>
          ))}
        </div>
        <p className="text-sm text-muted">
          Delivered merchandise after discounts and refunds. Excludes delivery fees. Ingredient cost uses recipes
          saved at checkout.
        </p>
        <form className={row} onSubmit={submit("expense")}>
          <Field name="name" label="Expense" />
          <Field name="cost" label="USD" type="number" min={0.01} step={0.01} />
          <button className="btn-outline" disabled={busy}>
            Add expense
          </button>
        </form>
        {d.expenses.map((x) => (
          <p key={x.id}>
            {x.name} · {usd(x.amount)}
          </p>
        ))}
      </Card>
      <div className={grid}>
        <div className="space-y-5">
          <Card title="Kitchen capacity">
            <form className="space-y-3" onSubmit={submit("capacity")}>
              <Field
                label="Orders per 15 minutes · 0 for unlimited"
                type="number"
                name="units"
                initial={d.kitchenLimit}
              />
              <button className="btn-primary" disabled={busy}>
                Save limit
              </button>
            </form>
            <p className="text-sm text-muted">
              Orders in the same slot add preparation time. A full slot closes to new orders.
            </p>
          </Card>
          <Card title="Pickup branches">
            <p>Each counter shares the main menu, stock, hours and kitchen limit.</p>
            {d.branches.map((b) => (
              <div key={b.id} className="space-y-2 border-t border-border pt-3">
                <p className="font-semibold">
                  {b.name} · {usd(b.sales)}
                </p>
                <p>{b.address}</p>
                <button className="btn-outline" disabled={busy} onClick={() => send("toggle", { id: b.id })}>
                  {b.open ? "Pause pickup" : "Resume pickup"}
                </button>
              </div>
            ))}
            <form onSubmit={submit("branch")} className="space-y-3">
              <Field label="Branch name" name="name" />
              <Field label="Pickup address" name="detail" />
              <button disabled={busy} className="btn-primary">
                Add branch
              </button>
            </form>
          </Card>
          <Card title="Supplier orders">
            <p>Drafts appear when stock reaches its threshold. Arrange delivery directly with the supplier.</p>
            {!d.supplies.length && <p>No open orders.</p>}
            {d.supplies.map((s) => {
              const i = ingredient(s.ingredientId);
              return (
                <div className="space-y-2 border-t border-border pt-3" key={s.id}>
                  <strong>
                    PO {s.id.slice(0, 8)} · {i?.supplier}
                  </strong>
                  <p>{stamp(s.createdAt)}</p>
                  <p>
                    {s.units} × {i?.name} · {usd(s.units * (i?.unitCost ?? 0))}
                  </p>
                  <button className="btn-outline" disabled={busy} onClick={() => send("receive", { id: s.id })}>
                    Receive stock
                  </button>
                </div>
              );
            })}
          </Card>
        </div>
        <div className="space-y-5">
          <Card title="Ingredient stock">
            {d.ingredients.map((i) => (
              <div key={i.id} className="border-b border-border pb-2">
                <strong>
                  {i.name} · {i.stock} left
                </strong>
                <p className="text-sm text-muted">
                  {i.supplier} · ${i.unitCost} each · Alert at {i.threshold}
                </p>
              </div>
            ))}
            <form onSubmit={submit("ingredient")} className="space-y-3">
              <Field label="Ingredient and unit" name="name" />
              <Field label="Supplier" name="detail" />
              <div className="grid grid-cols-2 gap-3">
                <Field label="Stock" name="units" type="number" />
                <Field label="Unit cost · USD" type="number" name="cost" step={0.0001} />
                <Field label="Reorder at" type="number" name="threshold" />
                <Field label="Batch size" type="number" name="batch" min={1} />
              </div>
              <button disabled={busy} className="btn-primary">
                Add ingredient
              </button>
            </form>
          </Card>
          <Card title="Recipes">
            {d.recipes.map((r) => (
              <p key={r.listingId + r.ingredientId}>
                {d.listings.find((x) => x.id === r.listingId)?.title} · {r.units} ×{" "}
                {ingredient(r.ingredientId)?.name}
              </p>
            ))}
            {!d.ingredients.length || !d.listings.length ? (
              <p>Add a product and an ingredient to set a recipe.</p>
            ) : (
              <form className="space-y-3" onSubmit={submit("recipe")}>
                <label className="label">
                  Product
                  <select name="listingId" className="input">
                    {d.listings.map((x) => (
                      <option key={x.id} value={x.id}>
                        {x.title}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="label">
                  Ingredient
                  <select name="id" className="input">
                    {d.ingredients.map((x) => (
                      <option key={x.id} value={x.id}>
                        {x.name}
                      </option>
                    ))}
                  </select>
                </label>
                <Field label="Units per serving · 0 removes this ingredient" type="number" name="units" />
                <button disabled={busy} className="btn-primary">
                  Update recipe
                </button>
              </form>
            )}
          </Card>
        </div>
      </div>
    </div>
  );
}
