import type { Metadata } from "next";
import Link from "next/link";
import { Suspense } from "react";
import { T } from "@/lib/i18n";
import OrderHistory from "@/components/OrderHistory";
import BackButton from "@/components/BackButton";

export const metadata: Metadata = { title: "My orders" };

export default function OrdersPage() {
  return (
    <div className="mx-auto max-w-3xl px-4 py-8">
      <BackButton href="/" />
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-3xl font-bold"><T k="orders.title" /></h1>
        <Link className="btn-outline" href="/groups"><T k="food.groups" /></Link>
      </div>
      {/* OrderHistory reads ?placed=… from the URL, which needs a Suspense boundary with cacheComponents. */}
      <Suspense fallback={<p className="mt-6 text-muted"><T k="common.loading" /></p>}>
        <OrderHistory />
      </Suspense>
    </div>
  );
}
