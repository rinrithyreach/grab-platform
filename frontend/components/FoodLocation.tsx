"use client";

import { useState } from "react";
import { useT } from "@/lib/i18n";
import { PLACES } from "@/lib/places";
import { getDeviceLocation } from "@/lib/merchant-location";

export type Point = { latitude: string; longitude: string };

export function RestaurantLocation({ latitude, longitude }: { latitude?: number | null; longitude?: number | null }) {
  const [point, setPoint] = useState<Point>({ latitude: String(latitude ?? ""), longitude: String(longitude ?? "") });
  return <FoodLocation restaurant value={point} onChange={setPoint} />;
}

export default function FoodLocation({ value, onChange, restaurant = false }: {
  value: Point; onChange: (point: Point) => void; restaurant?: boolean;
}) {
  const { pick, t } = useT();
  const [locating, setLocating] = useState(false);
  const [error, setError] = useState(false);
  const selected = PLACES.findIndex(p => p.lat === Number(value.latitude) && p.lng === Number(value.longitude));
  async function locate() {
    setLocating(true);
    setError(false);
    try {
      const point = await getDeviceLocation(navigator.geolocation, window.isSecureContext);
      onChange({ latitude: point.latitude.toFixed(6), longitude: point.longitude.toFixed(6) });
    } catch { setError(true); }
    finally { setLocating(false); }
  }
  return <fieldset className="w-full space-y-2 rounded-xl bg-background p-3" disabled={locating}>
    <legend className="label">{restaurant ? pick("Restaurant pickup point", "ទីតាំងភោជនីយដ្ឋាន") : pick("Delivery point", "ទីតាំងដឹកជូន")}</legend>
    <p className="text-xs text-muted">{pick("Choose a landmark or enter coordinates. Delivery costs $1 plus $0.30 per straight-line km before discounts.", "ជ្រើសទីតាំង ឬបញ្ចូលកូអរដោនេ។ ថ្លៃដឹក ១ ដុល្លារ បូក ០.៣០ ដុល្លារក្នុងមួយគីឡូម៉ែត្រត្រង់ មុនបញ្ចុះតម្លៃ។")}</p>
    {restaurant && <p className="text-xs text-muted">{pick("Clear both fields to use the GPS address on your profile, or the $1.50 flat fee if no GPS address is saved.", "លុបកូអរដោនេទាំងពីរដើម្បីប្រើទីតាំង GPS ក្នុងប្រវត្តិរូប ឬថ្លៃដឹក ១.៥០ ដុល្លារ បើគ្មាន GPS។")}</p>}
    <div className="flex flex-wrap gap-2">
      <select className="input min-w-0 flex-1" aria-label={pick("Landmark","ទីតាំង")} value={selected}
        onChange={e => {
          const p = PLACES[Number(e.target.value)];
          onChange({ latitude: String(p?.lat ?? ""), longitude: String(p?.lng ?? "") });
        }}>
        <option value={-1}>{pick("Custom location", "ទីតាំងផ្ទាល់ខ្លួន")}</option>
        {PLACES.map((p, i) => <option key={p.name} value={i}>{pick(p.name, p.km)}</option>)}
      </select>
      {restaurant && <button type="button" className="btn-outline text-sm" onClick={locate}>{t(locating ? "cart.detectingLocation" : "cart.detectLocation")}</button>}
    </div>
    {error && <p role="alert" className="text-sm text-red-600">{t("cart.locationUnavailable")}</p>}
    <div className="grid grid-cols-2 gap-2">
      {(["latitude", "longitude"] as const).map(key => {
        const limit = key === "latitude" ? 90 : 180;
        return <label key={key} className="text-xs text-muted">
          {key === "latitude" ? pick("Latitude","រយៈទទឹង") : pick("Longitude","រយៈបណ្ដោយ")}
          <input type="number" className="input mt-1" name={key} min={-limit} max={limit} step="any" value={value[key]}
            required={!restaurant || !!value.latitude || !!value.longitude}
            onChange={e => onChange({ ...value, [key]: e.target.value })} />
        </label>;
      })}
    </div>
  </fieldset>;
}
