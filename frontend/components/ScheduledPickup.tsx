import { useT } from "@/lib/i18n";
import { useNow } from "@/lib/clock";
import type { Ride } from "@/lib/api";

export function RideStatusLabel({ ride }: { ride: Ride }) {
  const { t, pick } = useT();
  const now = useNow();
  if (ride.expired) return pick("Expired", "ផុតកំណត់");
  if (ride.status === "Pending" && ride.scheduledFor && Date.parse(ride.scheduledFor) > now + 15 * 60_000)
    return pick("Scheduled", "បានកំណត់ពេល");
  return t(`rides.${ride.status}`);
}

export default function ScheduledPickup({ ride }: { ride: Ride }) {
  const { pick, dateLocale } = useT();
  const now = useNow();
  if (!ride.scheduledFor) return null;
  const pickup = new Date(ride.scheduledFor);
  return <div className="my-2 text-sm">
    <p className="font-semibold text-brand">{pick("Scheduled pickup · Phnom Penh", "ម៉ោងទទួល · ភ្នំពេញ")} · {pickup.toLocaleString(dateLocale, {
      timeZone: "Asia/Phnom_Penh", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit",
    })}</p>
    {ride.status === "Pending" && pickup.getTime() > now + 900_000 &&
      <p className="text-muted">{pick("Driver matching starts 15 minutes before pickup.", "ចាប់ផ្តើមស្វែងរកអ្នកបើកបរ ១៥ នាទីមុនម៉ោងទទួល។")}</p>}
  </div>;
}
