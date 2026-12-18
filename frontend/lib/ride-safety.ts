/**
 * Display rules for ride cancellation fees, no-shows and SOS. The backend decides and enforces
 * every rule; these helpers only mirror it so buttons appear at the right time.
 */
import type { Ride, RideCancellationQuote } from "./api";

type Choose = (en: string, km: string) => string;

/** The driver waits this long at the pickup point before a no-show can be reported. */
export const NO_SHOW_WAIT_MS = 5 * 60_000;
/** SOS stays available this long after a ride ends. */
export const SOS_AFTER_RIDE_MS = 30 * 60_000;

/** Cambodian national emergency lines. They are shown before anything loads so they work offline. */
export const EMERGENCY_NUMBERS = [
  { en: "Police", km: "ប៉ូលិស", number: "117" },
  { en: "Ambulance", km: "រថយន្តសង្គ្រោះ", number: "119" },
  { en: "Fire", km: "អគ្គិភ័យ", number: "118" },
] as const;

/** The late-cancellation and no-show fee by vehicle, never more than the fare. Guests are never charged. */
export function cancellationFee(ride: Pick<Ride, "vehicleType" | "fare" | "customerId">) {
  if (!ride.customerId) return 0;
  const fee = ride.vehicleType === "Motorcycle" ? 0.5 : ride.vehicleType === "Rickshaw" ? 0.75 : 1.5;
  return Math.min(fee, ride.fare);
}

/** When the assigned driver may report that the passenger did not come, or null if not yet possible. */
export function noShowFrom(ride: Pick<Ride, "status" | "arrivedAt" | "scheduledFor">): number | null {
  if (ride.status !== "Accepted" || !ride.arrivedAt) return null;
  const arrived = Date.parse(ride.arrivedAt);
  const pickup = ride.scheduledFor ? Date.parse(ride.scheduledFor) : 0;
  return Math.max(arrived, pickup) + NO_SHOW_WAIT_MS;
}

/** Active rides, and rides that ended less than 30 minutes ago. */
export function sosAvailable(ride: Pick<Ride, "status" | "completedAt" | "cancelledAt">, now: number) {
  if (ride.status === "Pending" || ride.status === "Accepted" || ride.status === "InProgress") return true;
  const ended = ride.completedAt ?? ride.cancelledAt;
  return !!ended && now > 0 && Date.parse(ended) > now - SOS_AFTER_RIDE_MS;
}

/** "4:05", for a countdown. */
export function countdown(ms: number) {
  const seconds = Math.max(0, Math.ceil(ms / 1000));
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
}

/** The passenger-facing explanation of a cancellation quote, translated by its stable code. */
export function quoteMessage(quote: RideCancellationQuote, arrived: boolean, pick: Choose, time: (iso: string) => string, money: (n: number) => string) {
  switch (quote.code) {
    case "pending": return pick("No driver has accepted yet, so cancelling is free.", "មិនទាន់មានអ្នកបើកបរទទួលនៅឡើយ ដូច្នេះការបោះបង់គឺឥតគិតថ្លៃ។");
    case "grace": return quote.freeUntil
      ? pick(`Cancelling is free until ${time(quote.freeUntil)}.`, `ការបោះបង់គឺឥតគិតថ្លៃរហូតដល់ ${time(quote.freeUntil)}។`)
      : pick("Cancelling is free.", "ការបោះបង់គឺឥតគិតថ្លៃ។");
    case "scheduled": return pick(`Scheduled rides can be cancelled free until ${time(quote.freeUntil!)}.`, `ការធ្វើដំណើរដែលបានកំណត់ពេល អាចបោះបង់ឥតគិតថ្លៃរហូតដល់ ${time(quote.freeUntil!)}។`);
    case "late": return pick("Your driver is late, so cancelling is free.", "អ្នកបើកបររបស់អ្នកមកយឺត ដូច្នេះការបោះបង់គឺឥតគិតថ្លៃ។");
    case "guest": return pick("Guest rides can be cancelled free.", "ការធ្វើដំណើរជាភ្ញៀវ អាចបោះបង់ឥតគិតថ្លៃ។");
    case "fee": return (arrived
      ? pick(`Your driver is waiting at the pickup point. Cancelling now costs ${money(quote.fee)}, paid to the driver.`, `អ្នកបើកបរកំពុងរង់ចាំនៅទីតាំងទទួល។ ការបោះបង់ឥឡូវនេះមានថ្លៃ ${money(quote.fee)} ដែលផ្តល់ទៅអ្នកបើកបរ។`)
      : pick(`Your driver is on the way. Cancelling now costs ${money(quote.fee)}, paid to the driver.`, `អ្នកបើកបរកំពុងធ្វើដំណើរមក។ ការបោះបង់ឥឡូវនេះមានថ្លៃ ${money(quote.fee)} ដែលផ្តល់ទៅអ្នកបើកបរ។`))
      + " " + pick("It is taken from your wallet, or added to your next ride if the wallet is short.", "ថ្លៃនេះកាត់ពីកាបូបរបស់អ្នក ឬបូកបញ្ចូលក្នុងការធ្វើដំណើរបន្ទាប់ ប្រសិនបើកាបូបមិនគ្រប់។");
    default: return quote.message;
  }
}

/** Lines describing who cancelled, any cancellation fee, and any earlier fee carried into this fare. */
export function feeLines(ride: Pick<Ride, "cancellationFee" | "feeStatus" | "carriedFee" | "cancelReason" | "cancelledBy">, pick: Choose, money: (n: number) => string) {
  const lines: string[] = [];
  if (ride.cancelledBy === "Driver" || ride.cancelledBy === "Merchant")
    lines.push(ride.cancelReason === "no-show"
      ? pick("Driver reported that you did not come to the pickup point.", "អ្នកបើកបររាយការណ៍ថាអ្នកមិនបានមកទីតាំងទទួល។")
      : pick("Cancelled by the driver.", "ត្រូវបានបោះបង់ដោយអ្នកបើកបរ។"));
  if (ride.cancellationFee) {
    const fee = money(ride.cancellationFee);
    lines.push(ride.feeStatus === "Charged" ? pick(`Cancellation fee ${fee} · paid from your wallet`, `ថ្លៃបោះបង់ ${fee} · បានបង់ពីកាបូប`)
      : ride.feeStatus === "Carried" ? pick(`Cancellation fee ${fee} · added to a later fare`, `ថ្លៃបោះបង់ ${fee} · បានបូកក្នុងថ្លៃធ្វើដំណើរក្រោយ`)
      : pick(`Cancellation fee ${fee} · added to your next ride`, `ថ្លៃបោះបង់ ${fee} · នឹងបូកក្នុងការធ្វើដំណើរបន្ទាប់`));
  }
  if (ride.carriedFee) lines.push(pick(`Includes ${money(ride.carriedFee)} from an earlier cancellation`, `រួមបញ្ចូល ${money(ride.carriedFee)} ពីការបោះបង់មុន`));
  return lines;
}

/** The text sent to an emergency contact. */
export function tripMessage(link: string, pick: Choose) {
  return pick(`I pressed SOS on my Grab ride. Follow my trip live: ${link}`, `ខ្ញុំបានចុច SOS ក្នុងការធ្វើដំណើរ Grab។ តាមដានដំណើររបស់ខ្ញុំផ្ទាល់៖ ${link}`);
}

/** An sms: link with a prefilled body. `?body=` works on Android and current iOS. */
export function smsLink(phone: string, body: string) {
  return `sms:${phone.replace(/[^+\d]/g, "")}?body=${encodeURIComponent(body)}`;
}
