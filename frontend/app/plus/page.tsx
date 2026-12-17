"use client";

import Link from "next/link";
import { useAuth } from "@/lib/auth";
import { Card, grid } from "@/components/Plus";

export default function Services() {
  const { user } = useAuth();
  const cards =
    user?.role === "Customer"
      ? [
          [
            "Plan a trip",
            "Compare road and direct estimates, add stops, share a Classic ride or schedule a series.",
            "/plus/trips",
          ],
          [
            "Shop smarter",
            "Build a seven-day menu and compare delivered basket prices across stores.",
            "/plus/shopping",
          ],
          ["Send a gift", "Share a wallet QR, send demo credits or activate GrabUnlimited.", "/plus/wallet"],
          [
            "Send parcels",
            "Upload a list of deliveries or open your existing parcels to share a tracking link.",
            "/plus/bulk",
          ],
        ]
      : user?.role === "Merchant"
        ? [
            [
              "Restaurant operations",
              "Manage pickup locations, ingredients, supplier orders and profit.",
              "/plus/kitchen",
            ],
            ["Express handoff", "Scan labels for your assigned parcels at pickup and delivery.", "/plus/scan"],
          ]
        : user?.role === "Admin"
          ? [
              ["Insights", "See retention, shopping activity and tomorrow’s demand forecast.", "/plus/analytics"],
              ["Parcel claims", "Review damage evidence and issue demo compensation.", "/plus/claims"],
            ]
          : [["Driver dashboard", "Find a job or enter a passenger’s PIN to start a trip.", "/driver"]];
  return (
    <div className={grid}>
      {cards.map(([title, body, href]) => (
        <Card title={title} key={href}>
          <p className="text-muted">{body}</p>
          <Link className="font-semibold text-brand" href={href}>
            Open {title.toLowerCase()} →
          </Link>
        </Card>
      ))}
    </div>
  );
}
