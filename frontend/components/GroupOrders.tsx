"use client";

import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import type { MerchantOffer, MerchantOrderItem, MerchantOrderStatus, PlaceOrderRequest } from "@/lib/api";
import { errorMessage, useAuth } from "@/lib/auth";
import { groupPath } from "@/lib/auth-destination";
import { money } from "@/lib/brand";
import { confirmDialog } from "@/lib/dialog";
import { useT } from "@/lib/i18n";
import { useResource } from "./Workspace";
import FoodLocation, { type Point } from "./FoodLocation";
import { DriverPin } from "./OrderTools";
import GroupMenu, { useGroupStore } from "./GroupMenu";

type Summary = { id: string; businessName: string; count: number; host: boolean; createdAt: string; locked: boolean; orderId: string | null };
type Person = {
  id: string; seat: number; host: boolean; me: boolean; name: string; items: MerchantOrderItem[];
  amount: number; fee: number; discount: number; approved: boolean;
};
type Tracking = {
  id: string; status: MerchantOrderStatus; estimatedDeliveryAt: string | null; readyAt: string | null;
  assigned: boolean; refund: string | null; driverLocation: { latitude: number; longitude: number; updatedAt: string } | null;
};
type Group = { id: string; revision: number; state: "Open" | "Locked" | "Placed" | "Expired" | "Cancelled"; store: string } &
  ({ joined: false } | { joined: true; merchantId: string; cartVersion: string; people: Person[]; address: string; demo: boolean; expiresAt: string; tracking: Tracking | null });
type Items = PlaceOrderRequest["items"];
const root = "food-groups";

export default function GroupOrders() {
  const search = useSearchParams();
  const { user, ready } = useAuth();
  const { pick, t } = useT();
  const id = search.get("id");
  const store = search.get("store");
  const path = id ? "/groups?id=" + id : store ? "/groups?store=" + store : "/groups";
  const next = "?next=" + encodeURIComponent(path);
  return <>
    <Link className="font-semibold text-brand" href={id || store ? "/groups" : "/food"}>← {id || store ? t("food.groups") : t("food.title")}</Link>
    <h1 className="text-3xl font-bold">{t("food.groups")}</h1>
    {path !== "/groups" && !groupPath(path) ? <p role="alert">{t("error.notFound")}</p> :
      !ready ? t("common.loading") : !user ? <div className="card space-y-4 p-6">
        <p>{pick("Sign in as a customer to share a meal and split the bill.", "ចូលគណនីអតិថិជនដើម្បីបញ្ជាទិញរួមគ្នា និងចែកថ្លៃ។")}</p>
        <div className="flex gap-3"><Link className="btn-primary" href={"/login" + next}>{t("nav.login")}</Link>
          <Link className="btn-outline" href={"/register" + next}>{t("register.submit")}</Link></div>
      </div> : user.role !== "Customer" ? <p>{pick("Use a customer account.", "សូមប្រើគណនីអតិថិជន។")}</p> :
      <div key={user.id + path} className="space-y-5">
        {id ? <Room id={id} /> : store ? <Start storeId={store} /> : <MyGroups />}
      </div>}
  </>;
}

function MyGroups() {
  const { pick, dateLocale } = useT();
  const { data, notice } = useResource<Summary[]>(root);
  const offers = useResource<MerchantOffer[]>("merchants/offers?service=GrabFood&page=1", 60000);
  const stores = [...new Map(offers.data?.map(o => [o.merchant.id, o.merchant])).values()];
  return <>
    <section className="space-y-3 rounded-2xl bg-brand-soft p-5 sm:p-7">
      <h2 className="text-xl font-bold">{pick("One delivery, separate wallets", "ដឹកជូនតែមួយ បង់ប្រាក់រៀងខ្លួន")}</h2>
      <p className="text-sm">{pick("Pick a restaurant and invite up to nine friends. Everyone pays for their own food and an equal part of delivery.",
        "ជ្រើសហាង ហើយអញ្ជើញមិត្តភក្តិដល់ ៩ នាក់។ ម្នាក់ៗបង់ថ្លៃម្ហូបខ្លួន និងចែកថ្លៃដឹកស្មើគ្នា។")}</p>
      <div className="flex flex-wrap gap-2">{stores.map(s => <Link key={s.id} className="btn-primary" href={"/groups?store=" + s.id}>{s.businessName} +</Link>)}
        <Link href="/food" className="btn-outline">{pick("Browse restaurants", "រកមើលហាង")}</Link></div>
      {offers.notice}
    </section>
    {notice}
    {data?.length === 0 && <p className="text-muted">{pick("Your groups will appear here.", "ក្រុមរបស់អ្នកនឹងបង្ហាញនៅទីនេះ។")}</p>}
    {data?.map(g => <Link key={g.id} href={"/groups?id=" + g.id} className="card flex flex-wrap items-center justify-between gap-3 p-5 hover:border-brand">
      <div><h2 className="font-bold">{g.businessName}</h2>
        <p className="text-sm text-muted">{new Date(g.createdAt).toLocaleString(dateLocale)} · {g.count} {pick("people", "នាក់")}{g.host && pick(" · Host", " · អ្នករៀបចំ")}</p>
      </div>
      <span className="text-sm font-bold text-brand">{g.orderId ? pick("View order", "មើលការបញ្ជាទិញ") :
        g.locked ? pick("Review shares", "ពិនិត្យចំណែក") : pick("Open cart", "បើកកន្ត្រក")} →</span>
    </Link>)}
  </>;
}

function DisplayName() {
  const { pick } = useT();
  return <label className="label">{pick("Name shown to the group", "ឈ្មោះដែលបង្ហាញក្នុងក្រុម")}
    <input name="name" required maxLength={32} className="input mt-1" autoComplete="nickname" /></label>;
}

function Start({ storeId }: { storeId: string }) {
  const { api } = useAuth();
  const { pick, t } = useT();
  const router = useRouter();
  const { store, error } = useGroupStore(storeId);
  const [point, setPoint] = useState<Point>({ latitude: "", longitude: "" });
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState("");
  if (error || !store) return <p role="status">{error || t("common.loading")}</p>;
  const m = store.merchant;
  if (m.service !== "GrabFood" || m.isOpen === false) return <p>{t("merchant.unavailable")}</p>;
  const needsPoint = m.pickupLatitude != null && m.pickupLongitude != null;
  return <form className="card mx-auto max-w-xl space-y-4 p-6" onSubmit={async e => {
    e.preventDefault();
    if (busy) return;
    setBusy(true); setFailure("");
    const form = new FormData(e.currentTarget);
    try {
      const result = await api.post<{ id: string }>(root, {
        merchantId: storeId, name: form.get("name"), address: form.get("address"),
        ...(needsPoint && { latitude: Number(point.latitude), longitude: Number(point.longitude) })
      });
      router.replace("/groups?id=" + result.id);
    } catch (err) { setFailure(errorMessage(err, t)); setBusy(false); }
  }}>
    <h2 className="text-xl font-bold">{m.businessName}</h2>
    <DisplayName />
    <label className="label">{pick("Shared delivery address", "អាសយដ្ឋានដឹកជញ្ជូនរួម")}
      <input className="input mt-1" required name="address" minLength={5} maxLength={300} placeholder="RULE, Gate 1, Phnom Penh" /></label>
    {needsPoint && <FoodLocation value={point} onChange={setPoint} />}
    <p className="text-sm text-muted">{pick("Anyone with your link can join while the cart is open and see this address. Share it privately. The cart expires in two hours.",
      "អ្នកដែលមានតំណអាចចូលរួមនៅពេលកន្ត្រកបើក ហើយមើលអាសយដ្ឋាននេះ។ សូមចែករំលែកជាឯកជន។ កន្ត្រកផុតកំណត់ក្នុង ២ ម៉ោង។")}</p>
    {failure && <p role="alert" className="text-red-600">{failure}</p>}
    <button className="btn-primary w-full" disabled={busy}>{t("food.startGroup")}</button>
  </form>;
}

function Invite({ id }: { id: string }) {
  const { pick } = useT();
  const [qr, setQr] = useState("");
  const [copied, setCopied] = useState(false);
  const url = new URL("/groups?id=" + id, window.location.origin);
  const link = url.href;
  useEffect(() => {
    let active = true;
    void import("qrcode").then(code => code.toDataURL(link, { width: 240, margin: 3 }))
      .then(value => { if (active) setQr(value); }).catch(() => {});
    return () => { active = false; };
  }, [link]);
  return <section className="card flex flex-wrap items-center gap-4 p-4">
    {/* eslint-disable-next-line @next/next/no-img-element */}
    {qr && <img className="size-32 rounded-lg" src={qr} alt={pick("Scan to join this order", "ស្កេនដើម្បីចូលរួម")} />}
    <div className="min-w-48 flex-1 space-y-2">
      <h2 className="font-bold">{pick("Invite friends", "អញ្ជើញមិត្តភក្តិ")}</h2>
      <input className="input text-xs" readOnly aria-label={pick("Invitation link", "តំណអញ្ជើញ")} value={link} onFocus={e => e.target.select()} />
      <button type="button" className="btn-outline text-sm" onClick={async e => {
        const input = e.currentTarget.previousElementSibling as HTMLInputElement;
        try { await navigator.clipboard.writeText(link); setCopied(true); } catch { input.select(); }
      }}>{copied ? pick("Copied", "បានចម្លង") : pick("Copy link", "ចម្លងតំណ")}</button>
      {["localhost", "127.0.0.1", "[::1]"].includes(url.hostname) && <p className="text-xs text-muted">
        {pick("This link works on this computer. Open the site using a shared network address before scanning on a phone.",
          "តំណនេះប្រើលើកុំព្យូទ័រនេះ។ សូមបើកគេហទំព័រតាមអាសយដ្ឋានបណ្ដាញរួម មុនស្កេនដោយទូរស័ព្ទ។")}</p>}
    </div>
  </section>;
}

function Room({ id }: { id: string }) {
  const { pick, t, dateLocale } = useT();
  const path = root + "/" + id;
  const { data: group, notice, post, busy } = useResource<Group>(path, 5000);
  const router = useRouter();
  if (!group) return notice;
  const send = (action: string, body?: object) => post(path, { action, revision: group.revision, ...body });
  const open = group.state === "Open";
  const locked = group.state === "Locked";
  if (group.state === "Expired" || group.state === "Cancelled") return <p className="card p-6">
    {pick("This group has closed. No wallets were charged.", "ក្រុមនេះបានបិទ។ មិនបានកាត់ប្រាក់ពីកាបូបឡើយ។")}</p>;
  if (!group.joined) return <form className="card mx-auto max-w-lg space-y-4 p-6" onSubmit={e => {
    e.preventDefault();
    void send("join", { name: new FormData(e.currentTarget).get("name") });
  }}>
    <h2 className="text-xl font-bold">{group.store}</h2>
    {open ? <>
      <p className="text-sm">{pick("Group members will see your name and items. You review your share before paying.", "សមាជិកនឹងឃើញឈ្មោះ និងមុខម្ហូបរបស់អ្នក។ ពិនិត្យចំណែកមុនបង់។")}</p>
      <DisplayName />
      <button className="btn-primary" disabled={busy}>{pick("Join group order", "ចូលរួមបញ្ជាទិញ")}</button>
    </> : <p>{pick("This group is no longer accepting members.", "ក្រុមនេះឈប់ទទួលសមាជិកហើយ។")}</p>}
    {notice}
  </form>;
  const me = group.people.find(p => p.me)!;
  const items: Items = me.items.map(i => ({ listingId: i.listingId, choiceId: i.choiceId, quantity: i.quantity,
    addOnIds: i.addOns?.map(a => a.id) }));
  const update = (items: Items) => void send("items", { cartVersion: group.cartVersion, items: items.filter(i => i.quantity > 0) });
  const complete = group.people.length >= 2 && group.people.every(p => p.items.length > 0);
  const total = group.people.reduce((sum, p) => sum + p.amount, 0);
  const approvals = group.people.filter(p => p.approved).length;
  return <>
    <header className="space-y-1 rounded-2xl bg-brand-soft p-5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-xl font-bold">{group.store}</h2>
        <strong className="text-sm text-brand">{group.people.length} {pick("people", "នាក់")} · {group.demo ? pick("Demo wallet", "កាបូបសាកល្បង") : pick("Live wallet", "កាបូបពិត")}</strong>
      </div>
      <p className="break-words text-sm">{group.address}</p>
      {!group.tracking && <p className="text-xs text-muted">{pick("Checkout by", "បង់ប្រាក់មុន")} {new Date(group.expiresAt).toLocaleString(dateLocale)}</p>}
    </header>
    {notice}
    <fieldset disabled={busy} className="grid min-w-0 items-start gap-5 lg:grid-cols-2">
      <div className="min-w-0 space-y-4">
        {open && <>
          {me.host && <Invite id={id} />}
          <GroupMenu id={group.merchantId} add={item => update([...items, item])} />
        </>}
        {locked && <section className="card space-y-3 p-5">
          <div className="flex justify-between gap-2 font-bold"><h2>{pick("Your share", "ចំណែករបស់អ្នក")}</h2>
            <span className="text-xl text-brand">{money(me.amount)}</span></div>
          <p className="text-sm">{pick("Everyone pays for their items. Delivery is split equally and automatic discounts are shared by item value.",
            "ម្នាក់ៗបង់តាមមុខម្ហូបរបស់ខ្លួន។ ចែកថ្លៃដឹកស្មើគ្នា និងចែកការបញ្ចុះតម្លៃតាមតម្លៃម្ហូប។")}</p>
          <p className="text-sm">{pick("All wallets are charged together when the last person approves. Reopening clears every approval.",
            "កាត់ប្រាក់រួមគ្នាពេលអ្នកចុងក្រោយយល់ព្រម។ បើកកន្ត្រកឡើងវិញនឹងលុបការយល់ព្រមទាំងអស់។")}</p>
          <p className="text-sm font-semibold" role="status">{approvals}/{group.people.length} {pick("approved", "បានយល់ព្រម")}</p>
          <progress className="w-full accent-emerald-600" max={group.people.length} value={approvals} aria-label={pick("Approvals", "ការយល់ព្រម")} />
          <button className="btn-primary w-full" disabled={me.approved} onClick={() => void send("approve")}>
            {me.approved ? pick("Approved · waiting for others", "បានយល់ព្រម · រង់ចាំអ្នកផ្សេង") :
              pick("Approve wallet payment", "យល់ព្រមបង់ពីកាបូប") + " · " + money(me.amount)}
          </button>
          <div className="flex flex-wrap justify-between gap-3 text-sm font-semibold">
            <Link className="text-brand" href="/wallet">{pick("Check balance or top up", "ពិនិត្យសមតុល្យ ឬបញ្ចូលប្រាក់")}</Link>
            <button className="underline" onClick={() => void send("reopen")}>{pick("Reopen cart", "បើកកន្ត្រកឡើងវិញ")}</button>
          </div>
        </section>}
        {group.tracking && <Track order={group.tracking} host={me.host} amount={me.amount} />}
      </div>
      <section className="card min-w-0 space-y-4 p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-lg font-bold">{pick("Shared cart", "កន្ត្រករួម")}</h2>
          {!open && <strong className="text-lg">{money(total)}</strong>}
        </div>
        {group.people.map(p => <div key={p.id} className="space-y-2 border-t border-border pt-3 text-sm">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <strong className={p.me ? "text-brand" : ""}>#{p.seat} {p.name}{p.me && pick(" (you)", " (អ្នក)")}{p.host && pick(" · Host", " · អ្នករៀបចំ")}</strong>
            {!open && <strong>{locked && p.approved && "✓ "}{money(p.amount)}</strong>}
            {open && me.host && !p.me && <button className="text-xs underline" onClick={async () => {
              if (await confirmDialog({ tone: "danger", title: pick("Remove this person and their items?", "ដកសមាជិកនេះ និងមុខម្ហូបរបស់គាត់ចេញ?") })) void send("remove", { memberId: p.id });
            }}>{pick("Remove", "ដកចេញ")}</button>}
          </div>
          {!p.items.length && <p className="text-muted">{pick("Choosing food…", "កំពុងជ្រើសម្ហូប…")}</p>}
          {p.items.map((line, index) => <div key={index} className="flex flex-wrap items-center justify-between gap-2">
            <span className="min-w-24 flex-1 break-words">{line.quantity} × {line.title}</span>
            {open && p.me && <div className="flex gap-1">
              {[-1, 1].map(delta => <button className="size-8 rounded-full border border-border font-bold hover:bg-brand-soft" key={delta}
                aria-label={(delta < 0 ? pick("Remove one", "ដកមួយ") : pick("Add one", "បន្ថែមមួយ")) + " " + line.title}
                onClick={() => update(items.map((item, i) => i === index ? { ...item, quantity: item.quantity + delta } : item))}>
                {delta < 0 ? "−" : "+"}</button>)}
            </div>}
            <span>{money(line.lineTotal)}</span>
          </div>)}
          {!open && <p className="text-xs text-muted">{t("cart.deliveryFee")} +{money(p.fee)}
            {p.discount > 0 && " · " + pick("Discount", "បញ្ចុះតម្លៃ") + " −" + money(p.discount)}</p>}
        </div>)}
        {open && me.host && <>
          <p className="text-sm text-muted">{pick("Invite at least one friend. Once everyone has chosen, lock the cart to calculate each share and request approval.",
            "អញ្ជើញមិត្តយ៉ាងតិចម្នាក់។ ពេលគ្រប់គ្នាជ្រើសរួច សូមចាក់សោកន្ត្រកដើម្បីគណនាចំណែក និងសុំការយល់ព្រម។")}</p>
          <button className="btn-primary w-full" disabled={!complete} onClick={() => void send("lock")}>{pick("Lock cart & split bill", "ចាក់សោកន្ត្រក និងចែកថ្លៃ")}</button>
        </>}
        {open && !me.host && <p className="text-sm text-muted">{pick("The host will lock the cart when everyone is ready.", "អ្នករៀបចំនឹងចាក់សោកន្ត្រកពេលគ្រប់គ្នារួចរាល់។")}</p>}
        {(open || (locked && me.host)) && <button className="text-sm text-red-600" onClick={async () => {
          if (await confirmDialog({ tone: "danger", title: me.host ? pick("Cancel for everyone?", "បោះបង់សម្រាប់គ្រប់គ្នា?") : pick("Leave and remove your items?", "ចាកចេញ និងលុបម្ហូបរបស់អ្នក?") })
            && await send(me.host ? "cancel" : "leave")) router.replace("/groups");
        }}>{me.host ? pick("Cancel group", "បោះបង់ក្រុម") : pick("Leave group", "ចាកចេញពីក្រុម")}</button>}
      </section>
    </fieldset>
  </>;
}

function Track({ order, host, amount }: { order: Tracking; host: boolean; amount: number }) {
  const { pick, t, dateLocale } = useT();
  const refunded = order.status === "Rejected" || order.status === "Cancelled" || order.refund === "Approved";
  const active = !refunded && order.status !== "Delivered";
  return <section className="card space-y-3 p-5">
    <h2 className="text-xl font-bold">#{order.id.slice(0, 8).toUpperCase()}</h2>
    <p role="status" className="font-semibold text-brand">{order.status === "Cancelled" ? pick("Group order cancelled", "ការបញ្ជាទិញជាក្រុមត្រូវបានបោះបង់") :
      order.status === "Rejected" ? pick("The restaurant declined this order.", "ហាងបានបដិសេធការបញ្ជាទិញនេះ។") : t(`orders.status.${order.status}`)}</p>
    <p>{refunded ? pick("Refunded to your wallet", "បានសងទៅកាបូបអ្នក") : pick("Paid from your wallet", "បានបង់ពីកាបូបអ្នក")} · {money(amount)}</p>
    {order.refund && !refunded && <p>{pick("Refund", "សងប្រាក់")} · {order.refund}</p>}
    {active && order.estimatedDeliveryAt && <p>{pick("Estimated arrival", "ពេលមកដល់ប្រហែល")} · {new Date(order.estimatedDeliveryAt).toLocaleTimeString(dateLocale)}</p>}
    {order.readyAt && order.status === "Accepted" && <p>{pick("Ready for pickup", "រួចរាល់សម្រាប់យក")}</p>}
    {active && order.assigned && <p>{pick("Driver assigned", "មានអ្នកដឹកជញ្ជូន")}</p>}
    {order.driverLocation && <DriverPin location={order.driverLocation} />}
    {host ? <Link href={"/orders?partner=" + order.id} className="btn-outline">{pick("Open host receipt", "បើកបង្កាន់ដៃអ្នករៀបចំ")}</Link> :
      active && <p className="text-sm text-muted">{pick("The host has the delivery PIN.", "អ្នករៀបចំមានលេខកូដទទួល។")}</p>}
  </section>;
}
