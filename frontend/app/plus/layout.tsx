"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useAuth } from "@/lib/auth";
import type { ReactNode } from "react";

const panels = [
  ["trips", "Trip planner", "Customer"],
  ["shopping", "Food & shopping", "Customer"],
  ["wallet", "Wallet & gifts", "Customer"],
  ["bulk", "Bulk parcels", "Customer"],
  ["kitchen", "Restaurant", "Merchant"],
  ["scan", "Scan parcels", "Merchant"],
  ["analytics", "Insights", "Admin"],
  ["claims", "Damage claims", "Admin", "Customer"],
];

export default function Layout({ children }: { children: ReactNode }) {
  const { ready, user } = useAuth();
  const path = usePathname();
  const menu = panels.filter(([, , ...roles]) => user && roles.includes(user.role));
  const active = menu.find(([slug]) => path === "/plus/" + slug);
  return (
    <div className="mx-auto max-w-5xl space-y-6 px-4 py-8">
      <header className="space-y-3">
        <Link
          href={user?.role === "Merchant" ? "/merchant" : user?.role === "Admin" ? "/admin" : "/"}
          className="text-sm font-semibold text-brand"
        >
          ← Back to {user?.role === "Admin" ? "admin" : user?.role === "Merchant" ? "dashboard" : "home"}
        </Link>
        <h1 className="text-3xl font-bold tracking-tight">{active?.[1] ?? "More services"}</h1>
        <nav className="flex flex-wrap gap-2" aria-label="Services">
          {menu.map(([slug, title]) => (
            <Link
              key={slug}
              href={"/plus/" + slug}
              aria-current={active?.[0] === slug ? "page" : undefined}
              className={
                "rounded-full border border-border px-4 py-2 text-sm font-semibold " +
                (active?.[0] === slug ? "bg-brand text-white" : "bg-surface hover:border-brand")
              }
            >
              {title}
            </Link>
          ))}
        </nav>
      </header>
      {!ready ? (
        <p>Loading…</p>
      ) : !user ? (
        <Link href="/login" className="btn-primary">
          Sign in to continue
        </Link>
      ) : active || path === "/plus" ? (
        <div key={user.id}>{children}</div>
      ) : (
        <p>This service requires a different account role.</p>
      )}
    </div>
  );
}
