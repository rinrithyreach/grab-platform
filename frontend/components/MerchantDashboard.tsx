"use client";

import Link from "next/link";
import { RestaurantLocation } from "./FoodLocation";
import { useNow } from "@/lib/clock";
import { useEffect, useState } from "react";
import type { MerchantDashboard as Dashboard, MerchantListing, MerchantProfile, MerchantProfileRequest } from "@/lib/api";
import CategoryPicker from "./CategoryPicker";
import { errorMessage, useAuth } from "@/lib/auth";
import { money } from "@/lib/brand";
import { useT } from "@/lib/i18n";
import { toast } from "@/lib/toast";
import { validRideWorkSchedule } from "@/lib/ride-work-schedule";
import MerchantProfileFields from "./MerchantProfileFields";
import MerchantOfferCard from "./MerchantOfferCard";
import RideWorkSchedule from "./RideWorkSchedule";
import MerchantRideRequests from "./MerchantRideRequests";
import { AddOnEditor, InventoryReport, type OptionDraft } from "./MerchantInventory";
import MerchantSalesPanel from "./MerchantSalesPanel";
import CourierPanel from "./CourierPanel";
import MerchantOrders from "./MerchantOrders";
import { DashboardSkeleton } from "./Skeleton";

function WorkScheduleEditor({ profile, onSaved }: { profile: MerchantProfile; onSaved: (value: MerchantProfile) => void }) {
  const { api } = useAuth();
  const { t } = useT();
  const [hours, setHours] = useState(profile.openingHours);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!validRideWorkSchedule(hours)) { setError(t("merchant.workInvalid")); return; }
    setBusy(true); setError("");
    try {
      onSaved(await api.updateMerchantProfile({ ...profile, openingHours: hours }));
      toast(t("merchant.saved"));
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }
  return <form onSubmit={submit} className="card mt-6 p-5 sm:p-7"><fieldset disabled={busy} className="space-y-5">
    <RideWorkSchedule value={hours} onChange={setHours} />
    {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{error}</p>}
    <button className="btn-primary">{t(busy ? "merchant.saving" : "merchant.saveWorkSchedule")}</button>
  </fieldset></form>;
}

function ProfileEditor({ initial, onSaved }: { initial: MerchantProfile; onSaved: (value: MerchantProfile) => void }) {
  const { api } = useAuth();
  const { t } = useT();
  const [profile, setProfile] = useState<MerchantProfileRequest>(initial);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!profile.address.trim()) { setError(t("merchant.location.required")); return; }
    if (profile.service !== "GrabRide" && profile.openingHours !== initial.openingHours && !validRideWorkSchedule(profile.openingHours)) { setError(t("merchant.workInvalid")); return; }
    setBusy(true); setError("");
    try {
      onSaved(await api.updateMerchantProfile({ ...profile, email: profile.email?.trim() || null,
        openingHours: profile.service === "GrabRide" && initial.service === "GrabRide" ? initial.openingHours : profile.openingHours }));
      toast(t("merchant.saved"));
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); }
  }
  return <form onSubmit={submit} className="card mt-6 p-5 sm:p-7"><fieldset disabled={busy} className="space-y-5">
    <h2 className="text-xl font-bold">{t(profile.service === "GrabRide" ? "merchant.riderInformation" : "merchant.profile")}</h2>
    <MerchantProfileFields value={profile} onChange={setProfile} showRideSchedule={false} />
    {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{error}</p>}
    <button className="btn-primary">{t(busy ? "merchant.saving" : profile.service === "GrabRide" ? "merchant.saveRiderProfile" : "merchant.saveProfile")}</button>
  </fieldset></form>;
}

function ListingEditor({ profile, initial, onSaved, onCancel }: {
  profile: MerchantProfile; initial?: MerchantListing; onSaved: (value: MerchantListing) => void; onCancel: () => void;
}) {
  const { api } = useAuth();
  const { t, pick } = useT();
  const [title, setTitle] = useState(initial?.title ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [stock, setStock] = useState(initial?.stock?.toString() ?? "");
  const [gallery, setGallery] = useState(initial?.gallery ?? []);
  const [addOns, setAddOns] = useState<OptionDraft[]>((initial?.addOns ?? []).map(a => ({ ...a, price: String(a.price) })));
  const [threshold, setThreshold] = useState(String(initial?.lowStockThreshold ?? 5));
  const [variants,setVariants] = useState((initial?.choices ?? []).map(v => ({ id:v.id, name:v.name, price:String(v.price), stock:String(v.stock), originalStock:v.stock as number | undefined })));
  const [price, setPrice] = useState(initial?.price.toString() ?? "");
  const [categoryId, setCategoryId] = useState(initial?.categoryId ?? null);
  const [published, setPublished] = useState(initial?.isPublished ?? false);
  const [featured, setFeatured] = useState(initial?.showInSlideshow ?? false);
  const [image, setImage] = useState({ id: initial?.imageId ?? "", imageUrl: initial?.imageUrl ?? "" });
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState("");
  const [busy, setBusy] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);

  function chooseFile(e: React.ChangeEvent<HTMLInputElement>) {
    const next = e.target.files?.[0];
    if (!next) return;
    if (!["image/jpeg", "image/png", "image/webp"].includes(next.type) || next.size > 2 * 1024 * 1024 || !next.size) {
      setError(t("merchant.imageError")); e.target.value = ""; return;
    }
    setFile(next); setPreview(URL.createObjectURL(next)); setError("");
  }

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!image.id && !file) { setError(t("merchant.imageRequired")); return; }
    setBusy(true); setError("");
    try {
      let uploaded = image;
      if (file) {
        setUploading(true);
        uploaded = await api.uploadMerchantImage(file);
        setImage(uploaded); setFile(null); setUploading(false);
      }
      const saved = await api.saveMerchantListing({ title, description, price: Number(price), gallery,
        addOns: addOns.map(a => ({ ...a, price: Number(a.price) })), lowStockThreshold: Number(threshold),
        choices:variants.map(v=>({...v,price:Number(v.price),stock:Number(v.stock)})),
        stock: stock === "" ? null : Number(stock), originalStock: initial?.stock ?? null, categoryId, imageId: uploaded.id, isPublished: published, showInSlideshow: featured }, initial?.id);
      onSaved(saved); toast(t("merchant.saved"));
    } catch (err) { setError(errorMessage(err, t)); }
    finally { setBusy(false); setUploading(false); }
  }

  return <section className="card mt-6 p-5 sm:p-7" aria-label={t(initial ? "merchant.editListing" : "merchant.newListing")}>
    <h2 className="text-xl font-bold">{t(initial ? "merchant.editListing" : "merchant.newListing")}</h2>
    <div className="mt-5 grid items-start gap-8 lg:grid-cols-[1.2fr_1fr]">
      <form onSubmit={submit}><fieldset disabled={busy} className="space-y-5">
        <div><label className="label" htmlFor="listing-title">{t("merchant.listingTitle")}</label><input id="listing-title" className="input" required minLength={2} maxLength={120} value={title} onChange={(e) => setTitle(e.target.value)} /></div>
        <div><label className="label" htmlFor="listing-description">{t("merchant.listingDescription")}</label><textarea id="listing-description" className="input h-auto min-h-28 py-3" required minLength={10} maxLength={1500} rows={4} value={description} onChange={(e) => setDescription(e.target.value)} /></div>
        <div><label className="label" htmlFor="listing-price">{t("merchant.price")}</label><input id="listing-price" className="input" type="number" inputMode="decimal" required min="0.01" max="999999.99" step="0.01" value={price} onChange={(e) => setPrice(e.target.value)} /></div>
        <div>
          <label className="label" htmlFor="listing-stock">{pick("Available quantity", "ចំនួននៅសល់")}</label>
          <input id="listing-stock" className="input" type="number" min="0" max="1000000000" step="1" inputMode="numeric"
            placeholder={pick("Unlimited", "មិនកំណត់")} value={stock} onChange={e => setStock(e.target.value)} aria-describedby="stock-help" />
          <p className="mt-2 text-xs text-muted" id="stock-help">{pick("Leave blank for unlimited stock. Enter 0 to show sold out.", "ទុកទទេសម្រាប់ស្តុកមិនកំណត់។ បញ្ចូល 0 ដើម្បីបង្ហាញថាអស់ស្តុក។")}</p>
        </div>
        <label className="label">{pick("Low stock alert for this item and variants", "ជូនដំណឹងស្តុកទាបសម្រាប់ផលិតផលនិងជម្រើស")}
          <input className="input" required type="number" min="0" max="1000000" value={threshold} onChange={e => setThreshold(e.target.value)} />
        </label>
        <AddOnEditor items={addOns} change={setAddOns} />
        <div className="space-y-3 rounded-xl border border-border p-3">
          <h3 className="font-semibold">{pick("Variants","ជម្រើសផលិតផល")}</h3>
          <p className="text-xs text-muted">{pick("The price and stock above apply to the standard item. Add a separate price and stock for each option.","កំណត់តម្លៃ និងស្តុកសម្រាប់ជម្រើសនីមួយៗ។")}</p>
          {variants.map((v,i)=><div key={v.id ?? i} className="grid grid-cols-2 gap-2">
            <label className="label col-span-2">{pick("Option name","ឈ្មោះជម្រើស")}
              <input required maxLength={45} className="input" value={v.name} onChange={e=>setVariants(variants.map(x=>x===v?{...x,name:e.target.value}:x))}/></label>
            <label className="label">USD<input className="input" required type="number" min=".01" step=".01" value={v.price} onChange={e=>setVariants(variants.map(x=>x===v?{...x,price:e.target.value}:x))}/></label>
            <label className="label">{pick("Stock","ស្តុក")}<input className="input" required type="number" min="0" max="1000000" value={v.stock} onChange={e=>setVariants(variants.map(x=>x===v?{...x,stock:e.target.value}:x))}/></label>
            <button type="button" className="text-left text-sm text-red-600" onClick={()=>setVariants(variants.filter(x=>x!==v))}>{pick("Remove","លុប")}</button>
          </div>)}
          <button type="button" className="btn-outline text-sm" disabled={variants.length>=12} onClick={()=>setVariants([...variants,{name:"",price,stock:"",originalStock:undefined,id:undefined}])}>{pick("+ Add variant","បន្ថែមជម្រើស")}</button>
        </div>
        <div className="space-y-2">
          <label className="label">{pick("Extra photos (up to 5)","រូបថតបន្ថែម (៥ រូប)")}
            <input type="file" className="input mt-1" multiple accept="image/jpeg,image/png,image/webp" disabled={gallery.length>=5} onChange={async e=>{
              const files=Array.from(e.target.files??[]); e.target.value="";
              if (gallery.length+files.length>5 || files.some(f=>f.size>2097152)) { setError(pick("Up to 5 images, 2 MB each.","រូបភាព ៥ រូប មិនលើស ២ MB ក្នុងមួយរូប។")); return; }
              setBusy(true); setError("");
              try { for(const file of files) { const uploaded=await api.uploadMerchantImage(file); setGallery(old=>[...old,uploaded.id]); } }
              catch(err){ setError(errorMessage(err,t)); } finally { setBusy(false); }
            }}/>
          </label>
          <div className="flex flex-wrap gap-2">{gallery.map(id=><button key={id} type="button" className="text-xs text-red-600" onClick={()=>setGallery(gallery.filter(x=>x!==id))}>
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img className="size-16 rounded-lg object-cover" src={api.productPhoto(id)} alt=""/>{pick("Remove","លុប")}
          </button>)}</div>
        </div>
        {profile.service !== "GrabRide" && <CategoryPicker service={profile.service} value={categoryId} onChange={setCategoryId} />}
        <div><label className="label" htmlFor="listing-image">{t("merchant.image")}</label><input id="listing-image" type="file" accept="image/jpeg,image/png,image/webp" onChange={chooseFile} aria-describedby="listing-image-hint" className="block w-full rounded-xl border border-border p-3 text-sm file:mr-3 file:rounded-lg file:border-0 file:bg-brand-soft file:px-3 file:py-2 file:font-semibold file:text-brand" /><p id="listing-image-hint" className="mt-2 text-xs text-muted">{t("merchant.imageHint")}</p></div>
        <div className="space-y-3 rounded-xl bg-brand-soft p-4">
          <label className="flex items-center gap-3 text-sm font-semibold"><input type="checkbox" className="h-4 w-4 accent-brand" checked={published} onChange={(e) => setPublished(e.target.checked)} />{t("merchant.publish")}</label>
          <label className="flex items-center gap-3 text-sm"><input type="checkbox" className="h-4 w-4 accent-brand" checked={featured} onChange={(e) => setFeatured(e.target.checked)} />{t("merchant.slideshow")}</label>
          <p className="text-xs leading-relaxed text-muted">{t("merchant.slideshowHint")}</p>
        </div>
        {error && <p role="alert" className="text-sm text-red-600 dark:text-red-400">{error}</p>}
        <div className="flex flex-wrap gap-3"><button className="btn-primary">{t(uploading ? "merchant.uploading" : busy ? "merchant.saving" : "merchant.saveListing")}</button><button type="button" className="btn-outline" onClick={onCancel}>{t("merchant.cancel")}</button></div>
      </fieldset></form>
      <aside><h3 className="font-semibold">{t("merchant.preview")}</h3><p className="mb-4 mt-1 text-xs text-muted">{t("merchant.previewHint")}</p><MerchantOfferCard preview offer={{ id: "preview", stock: stock === "" ? null : Number(stock), title: title || t("merchant.listingTitle"), description: description || t("merchant.listingDescription"), price: Number(price), imageUrl: preview || image.imageUrl, merchant: profile }} /></aside>
    </div>
  </section>;
}

export default function MerchantDashboard() {
  const { api } = useAuth();
  const { t, pick } = useT();
  const now = useNow();
  const [data, setData] = useState<Dashboard | null>(null);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);
  // Orders first: that is where new customer orders arrive.
  const [tab, setTab] = useState<"orders" | "listings" | "profile" | "sales" | "courier">("orders");
  const [pending, setPending] = useState(0);
  const [editor, setEditor] = useState<MerchantListing | "new" | null>(null);

  useEffect(() => {
    const ctrl = new AbortController();
    api.merchantDashboard(ctrl.signal).then((result) => { setData(result); setError(""); })
      .catch((err) => { if (!ctrl.signal.aborted) setError(errorMessage(err, t)); });
    return () => ctrl.abort();
  }, [api, t, retry]);

  useEffect(() => {
    if (editor !== null || !data?.profile.service || tab === "profile" || data.profile.service === "GrabRide") return;
    const ctrl = new AbortController();
    let busy = false;
    const refresh = async () => {
      if (busy) return;
      busy = true;
      try {
        const latest = await api.merchantDashboard(ctrl.signal);
        if (!ctrl.signal.aborted) setData(latest);
      } catch { /* keep the last successful dashboard */ }
      finally { busy = false; }
    };
    const timer = setInterval(() => { if (document.visibilityState !== "hidden") void refresh(); }, 5000);
    window.addEventListener("grab:changed", refresh);
    window.addEventListener("focus", refresh);
    return () => { ctrl.abort(); clearInterval(timer); window.removeEventListener("grab:changed", refresh); window.removeEventListener("focus", refresh); };
  }, [api, tab, editor, data?.profile.service]);

  if (!data && !error) return <DashboardSkeleton />;
  if (!data) return <div className="mx-auto max-w-6xl px-4 py-10"><div className="card space-y-4 p-6"><p role="alert">{error}</p><button className="btn-outline" onClick={() => { setError(""); setRetry((n) => n + 1); }}>{t("merchant.retry")}</button></div></div>;

  if (data.profile.approval && data.profile.approval !== "Approved") return <div className="mx-auto max-w-3xl px-4 py-8">
    <section className="card space-y-3 p-6">
      <p className="text-sm font-bold text-brand">{data.profile.businessName}</p>
      <h1 className="text-2xl font-bold">{data.profile.approval === "Pending" ? pick("Awaiting approval", "កំពុងរង់ចាំការអនុម័ត") : pick("Application declined", "ពាក្យស្នើសុំត្រូវបានបដិសេធ")}</h1>
      <p>{data.profile.approvalNote || pick("An administrator will review your details before you can accept work or publish products.", "អ្នកគ្រប់គ្រងនឹងពិនិត្យព័ត៌មានមុនពេលអ្នកចាប់ផ្ដើមការងារ។")}</p>
      <div className="flex flex-wrap gap-2"><button className="btn-primary" onClick={() => setRetry(n => n+1)}>{pick("Check status", "ពិនិត្យស្ថានភាព")}</button>
      <Link href="/support" className="btn-outline">{t("help.title")}</Link><Link href="/security" className="btn-outline">{t("auth.security")}</Link></div>
    </section>
    <ProfileEditor initial={data.profile} onSaved={profile => setData({ ...data, profile })} />
  </div>;
  if (data.profile.service === "GrabRide") return <div className="mx-auto max-w-4xl px-4 py-8">
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div><p className="text-sm font-semibold text-brand">GrabRide · {data.profile.ownerName}</p><h1 className="mt-2 text-3xl font-bold">{t("merchant.rideDashboard")}</h1><p className="mt-2 text-muted">{t("merchant.rideDashboardIntro")}</p></div>
      <Link href="/" className="btn-outline text-sm">{t("merchant.viewHome")} ↗</Link>
    </div>
    <Link className="btn-outline mt-3" href="/messages">{pick("Messages","សារ")}</Link>
    <MerchantRideRequests key={`${data.profile.id}-requests`} />
    <WorkScheduleEditor key={data.profile.id} profile={data.profile} onSaved={(profile) => setData((previous) => previous ? { ...previous, profile } : previous)} />
    <ProfileEditor key={`${data.profile.id}-profile`} initial={data.profile} onSaved={(profile) => setData((previous) => previous ? { ...previous, profile } : previous)} />
  </div>;

  const lowStock = data.listings.filter(l => l.isPublished && ((l.stock != null && l.stock <= (l.lowStockThreshold ?? 5)) ||
    l.choices?.some(v => v.stock <= (l.lowStockThreshold ?? 5))));
  const tabs = [
    ["orders", t("merchant.orders")],
    ["listings", t("merchant.listings")],
    ["sales", pick("Sales", "ការលក់")],
    ["courier", pick("Parcel requests", "សំណើដឹកកញ្ចប់")],
    ["profile", t("merchant.profile")],
  ] as const;
  const publishedCount = data.listings.filter((l) => l.isPublished).length;
  return <div className="mx-auto max-w-6xl px-4 py-8">
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div><p className="text-sm font-semibold text-brand">{data.profile.service} · {data.profile.businessName}</p><h1 className="mt-2 text-3xl font-bold">{t("merchant.dashboard")}</h1><p className="mt-2 text-muted">{t("merchant.dashboardIntro")}</p></div>
      <div className="flex flex-wrap gap-2">{publishedCount > 0 && <Link href={`/partners/${data.profile.id}`} className="btn-outline text-sm">{t("merchant.viewStore")} ↗</Link>}<Link href="/" className="btn-outline text-sm">{t("merchant.viewHome")} ↗</Link></div>
    </div>
    <div className="mt-5 flex flex-wrap items-center gap-3">
      <Link className="btn-outline" href="/plus">Kitchen & parcel tools</Link>
      <Link className="btn-outline" href="/earnings">{pick("Earnings & payouts","ចំណូល និងការទូទាត់")}</Link>
      <Link className="btn-outline" href="/messages">{pick("Messages","សារ")}</Link>
    </div>
    <details className="card mt-4 p-4">
      <summary className="cursor-pointer font-semibold">{pick("Store availability","ការបើកហាង")} · {data.profile.pausedUntil && Date.parse(data.profile.pausedUntil)>now ? new Date(data.profile.pausedUntil).toLocaleString(undefined,{timeZone:"Asia/Phnom_Penh"}) : pick("Regular hours","ម៉ោងធម្មតា")} {data.profile.service==="GrabExpress" && " · "+(data.profile.courierVehicle ?? "Motorcycle")}</summary>
      <form data-availability className="mt-4 flex flex-wrap items-end gap-3" onSubmit={async e=>{
        e.preventDefault(); const form=new FormData(e.currentTarget);
        const date=String(form.get("until")||"");
        try {
          await api.post("merchants/availability",{
            clearPickup: form.has("latitude") && !form.get("latitude") && !form.get("longitude"),
            ...(form.get("latitude") && form.get("longitude") ? {
              pickupLatitude: Number(form.get("latitude")), pickupLongitude: Number(form.get("longitude")),
            } : {}),
            pausedUntil:date ? date+":00+07:00" : null,courierVehicle:form.get("vehicle")??"Motorcycle" });
          setData(await api.merchantDashboard()); toast(t("merchant.saved"));
        } catch(err){toast(errorMessage(err,t),"error");}
      }}>
        {data.profile.service === "GrabFood" && <RestaurantLocation key={[data.profile.address, data.profile.pickupLatitude, data.profile.pickupLongitude].join("|")} latitude={data.profile.pickupLatitude} longitude={data.profile.pickupLongitude} />}
        <label className="label">{pick("Pause orders until · Phnom Penh (blank to reopen)","ផ្អាករហូតដល់ · ម៉ោងភ្នំពេញ")}
          <input className="input mt-1" type="datetime-local" name="until" defaultValue={data.profile.pausedUntil && Date.parse(data.profile.pausedUntil)>now?new Date(Date.parse(data.profile.pausedUntil)+25200000).toISOString().slice(0,16):""}/></label>
        {data.profile.service==="GrabExpress" && <label className="label">{pick("Courier vehicle","យានដឹកជញ្ជូន")}
          <select className="input mt-1" name="vehicle" defaultValue={data.profile.courierVehicle}>{["Motorcycle","Rickshaw","Car"].map(v=><option key={v}>{v}</option>)}</select></label>}
        <button className="btn-primary">{t("profile.save")}</button>
      </form>
    </details>
    <div className="mt-7 grid grid-cols-3 gap-3">{([
      ["merchant.total", data.listings.length], ["merchant.published", publishedCount], ["merchant.draft", data.listings.length - publishedCount],
    ] as const).map(([key, count]) => <div key={key} className="card p-4 sm:p-5"><p className="text-xs text-muted sm:text-sm">{t(key)}</p><p className="mt-1 text-3xl font-bold">{count}</p></div>)}</div>
    {lowStock.length > 0 && <button type="button" className="mt-4 w-full rounded-xl bg-amber-100 p-3 text-left text-sm font-semibold text-amber-950"
      onClick={() => { setTab("listings"); setEditor(null); }}>
      {pick("Low or sold out", "ស្តុកទាប ឬអស់ស្តុក")} ({lowStock.length}) · {lowStock.slice(0, 3).map(l => l.title).join(", ")} →
    </button>}
    <div className="mt-7 flex flex-wrap gap-2 border-b border-border pb-3">
      {tabs.map(([item, label]) => item === "courier" && data.profile.service !== "GrabExpress" ? null :
        <button key={item} aria-pressed={tab === item} onClick={() => { setTab(item); setEditor(null); }}
          className={`${tab === item ? "btn-primary" : "btn-outline"} gap-2 text-sm`}>
          {label}{item === "orders" && pending > 0 && <span className="rounded-full bg-accent px-2 py-0.5 text-xs font-bold text-black" aria-label={`${t("merchant.pendingOrders")}: ${pending}`}>{pending}</span>}
        </button>)}
    </div>
    {/* Kept mounted so the new-order count stays live on the other tabs. */}
    <div hidden={tab !== "orders"}><MerchantOrders key={data.profile.id} onPending={setPending} /></div>
    {tab === "sales" && <MerchantSalesPanel key={data.profile.id} service={data.profile.service} />}
    {tab === "courier" && data.profile.service === "GrabExpress" && <CourierPanel key={data.profile.id} />}
    {tab === "profile" ? <ProfileEditor initial={data.profile} onSaved={(profile) => setData({ ...data, profile })} /> : tab === "listings" && <>
      {editor !== null ? <ListingEditor key={editor === "new" ? "new" : editor.id} profile={data.profile} initial={editor === "new" ? undefined : editor} onCancel={() => setEditor(null)} onSaved={(listing) => {
        setData((previous) => previous ? { ...previous, listings: [listing, ...previous.listings.filter((l) => l.id !== listing.id)] } : previous); setEditor(null);
      }} /> : <>
        <InventoryReport />
        <div className="mt-6 flex items-center justify-between gap-3"><h2 className="text-xl font-bold">{t("merchant.listings")}</h2><button className="btn-primary text-sm" onClick={() => setEditor("new")}>+ {t("merchant.newListing")}</button></div>
        {data.listings.length === 0 ? <div className="card mt-5 p-8 text-center"><p className="text-4xl" aria-hidden>🏪</p><p className="mx-auto mt-4 max-w-lg text-muted">{t("merchant.noListings")}</p></div> : <div className="mt-5 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">{data.listings.map((listing) => <article key={listing.id} className="card overflow-hidden">
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src={listing.imageUrl} alt={listing.title} loading="lazy" className="aspect-[16/10] w-full object-cover" />
          <div className="space-y-3 p-5"><div className="flex flex-wrap gap-2"><span className={`rounded-full px-2 py-1 text-xs font-semibold ${listing.isPublished ? "bg-brand-soft text-brand" : "bg-background text-muted"}`}>{t(listing.isPublished ? "merchant.published" : "merchant.draft")}</span>{listing.isPublished && listing.showInSlideshow && <span className="rounded-full bg-accent/15 px-2 py-1 text-xs">{t("merchant.featured")}</span>}</div><h3 className="break-words font-bold">{listing.title}</h3>
            <p className={listing.stock != null && listing.stock <= (listing.lowStockThreshold ?? 5) ? "text-sm font-bold text-amber-700 dark:text-amber-300" : "text-sm text-muted"}>
              {listing.stock == null ? pick("Unlimited stock", "ស្តុកមិនកំណត់") : listing.stock === 0 ? t("wish.unavailable") : pick(`${listing.stock} available`, `នៅសល់ ${listing.stock}`)}
            </p>
            {listing.choices?.filter(v => v.stock <= (listing.lowStockThreshold ?? 5)).map(v =>
              <p className="text-xs font-semibold text-amber-700 dark:text-amber-300" key={v.id}>{v.name} · {v.stock}</p>)}
            <p className="line-clamp-2 text-sm text-muted">{listing.description}</p><div className="flex items-center justify-between gap-3"><p className="font-bold">{money(listing.price)}</p><button className="btn-outline h-9 px-4 text-sm" aria-label={`${t("merchant.edit")}: ${listing.title}`} onClick={() => setEditor(listing)}>{t("merchant.edit")}</button></div></div>
        </article>)}</div>}
      </>}
    </>}
  </div>;
}
