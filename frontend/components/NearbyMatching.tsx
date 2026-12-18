"use client";

import { useEffect, useState } from "react";
import { useAuth } from "@/lib/auth";
import { useT } from "@/lib/i18n";

export default function NearbyMatching() {
  const { api, user } = useAuth();
  const { pick } = useT();
  const [state, setState] = useState<"off" | "locating" | "on" | "error">("off");
  const enabled = state === "locating" || state === "on";
  const owner = user?.id;

  useEffect(() => {
    if (!enabled || !owner) return;
    let active = true;
    let pending = false;
    const current = () => active && api.getSession()?.user.id === owner;
    const fail = () => { if (current()) setState("error"); };
    const update = () => {
      if (!current() || pending || document.visibilityState === "hidden") return;
      if (!navigator.geolocation) return fail();
      pending = true;
      navigator.geolocation.getCurrentPosition(async ({ coords }) => {
        if (!current()) return;
        try {
          await api.post("driver-jobs/nearby", { latitude: coords.latitude, longitude: coords.longitude });
          if (current()) {
            setState("on");
            window.dispatchEvent(new Event("grab:changed"));
          }
        } catch { fail(); }
        finally { pending = false; }
      }, fail, { timeout: 12000, maximumAge: 30000 });
    };
    update();
    const timer = setInterval(update, 60000);
    document.addEventListener("visibilitychange", update);
    return () => {
      active = false;
      clearInterval(timer);
      document.removeEventListener("visibilitychange", update);
      if (api.getSession()?.user.id === owner)
        void api.post("driver-jobs/nearby").then(() => window.dispatchEvent(new Event("grab:changed"))).catch(() => {});
    };
  }, [api, enabled, owner]);

  return <section className="card flex flex-wrap items-center justify-between gap-4 p-5">
    <div className="max-w-md">
      <h2 className="font-bold">{pick("Nearby matching", "ស្វែងរកការងារជិតខ្ញុំ")}</h2>
      <p className="mt-1 text-sm text-muted" role="status">{state === "error"
        ? pick("Could not share location. Check permissions and try again.", "មិនអាចចែករំលែកទីតាំង។ សូមពិនិត្យសិទ្ធិហើយសាកម្តងទៀត។")
        : state === "locating" ? pick("Finding your location…", "កំពុងស្វែងរកទីតាំង…")
        : pick("Get 30-second offers within 10 km based on your vehicle, workload and pickup time. Your location refreshes every minute, expires after two minutes and appears by area to authorized dispatch staff.", "ទទួលការផ្តល់ការងារ ៣០ វិនាទី ក្នុងចម្ងាយ ១០ គីឡូម៉ែត្រ តាមយានយន្ត បន្ទុកការងារ និងពេលទទួល។ ទីតាំងធ្វើបច្ចុប្បន្នភាពរាល់នាទី ផុតកំណត់ក្រោយពីរនាទី ហើយបង្ហាញតាមតំបន់ដល់បុគ្គលិកមានសិទ្ធិ។")}</p>
    </div>
    <button type="button" aria-pressed={enabled} className={enabled ? "btn-outline" : "btn-primary"}
      onClick={() => setState(enabled ? "off" : "locating")}>
      {enabled ? pick("Stop matching", "បញ្ឈប់") : pick("Use my location", "ប្រើទីតាំងរបស់ខ្ញុំ")}
    </button>
  </section>;
}
