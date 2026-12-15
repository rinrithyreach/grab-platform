import { Suspense } from "react";
import { T } from "@/lib/i18n";
import GroupOrders from "@/components/GroupOrders";

export const metadata = { title: "Group orders", robots: { index: false } };

export default function GroupPage() {
  return <div className="mx-auto max-w-5xl space-y-5 px-4 py-8">
    <Suspense fallback={<p role="status"><T k="common.loading" /></p>}>
      <GroupOrders />
    </Suspense>
  </div>;
}
