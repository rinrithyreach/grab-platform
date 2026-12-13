"use client";

import Link from "next/link";
import BackButton from "@/components/BackButton";
import MerchantOffers from "@/components/MerchantOffers";
import { useT } from "@/lib/i18n";

/** Keep store checkout separate from sending a customer's own parcels. */
export default function ExpressPage() {
  const { t } = useT();

  return (
    <div className="mx-auto max-w-6xl px-4 py-8">
      <BackButton href="/" />
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div><h1 className="text-3xl font-bold">{t("express.title")}</h1><p className="mt-1 text-muted">{t("express.subtitle")}</p></div>
        <div className="flex flex-wrap gap-2">
          <Link href="/express/send" className="btn-primary">{t("express.sendParcel")}</Link>
          <Link href="/deliveries" className="btn-outline">{t("nav.deliveries")}</Link>
          <Link href="/orders" className="btn-outline">{t("nav.myOrders")}</Link>
        </div>
      </div>
      <MerchantOffers service="GrabExpress" />
    </div>
  );
}
