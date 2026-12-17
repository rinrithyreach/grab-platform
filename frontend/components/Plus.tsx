"use client";

import { useAuth } from "@/lib/auth";
import { useEffect, useRef, useState, type ReactNode } from "react";
import QRCode from "qrcode";

export const stamp = (value: string) =>
  new Date(value).toLocaleString("en-GB", { timeZone: "Asia/Phnom_Penh", dateStyle: "medium", timeStyle: "short" });
export const local = (raw: string) => (raw ? raw + ":00+07:00" : null);
export const usd = (n: number) => "$" + n.toFixed(2);
export const grid = "grid gap-5 lg:grid-cols-2 items-start";
export const row = "flex flex-wrap items-center gap-3";
export const problem = (e: unknown) => (e instanceof Error ? e.message : "Unable to complete the request.");

export function Card({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="card min-w-0 space-y-4 p-5 sm:p-6">
      <h2 className="text-xl font-bold tracking-tight">{title}</h2>
      {children}
    </section>
  );
}

export function useTask() {
  const { api } = useAuth();
  const lock = useRef(false);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState({ error: false, text: "" });
  async function run(action: () => Promise<string | void>) {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setNotice({ error: false, text: "" });
    try {
      setNotice({ error: false, text: (await action()) || "" });
    } catch (error) {
      setNotice({ error: true, text: problem(error) });
    } finally {
      setBusy(false);
      lock.current = false;
    }
  }
  const message = notice.text && (
    <p
      role={notice.error ? "alert" : "status"}
      className={
        notice.error
          ? "rounded-xl bg-red-50 p-3 text-red-800"
          : "rounded-xl bg-brand-soft p-3 font-medium text-brand"
      }
    >
      {notice.text}
    </p>
  );
  return { api, busy, run, message };
}

export function useFeed<T>(path: string, ms = 0) {
  const { api } = useAuth();
  const [revision, update] = useState(0);
  const [data, setData] = useState<T>();
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    async function read() {
      try {
        const result = await api.read<T>("plus/" + path, controller.signal);
        if (!controller.signal.aborted) {
          setData(result);
          setError("");
        }
      } catch (e) {
        if (!controller.signal.aborted) setError(problem(e));
      }
    }
    void read();
    const timer = ms
      ? window.setInterval(() => {
          if (!document.hidden) void read();
        }, ms)
      : undefined;
    return () => {
      controller.abort();
      window.clearInterval(timer);
    };
  }, [api, path, ms, revision]);
  const refresh = () => update((n) => n + 1);
  const status = error ? (
    <p role="alert">
      {error}{" "}
      <button type="button" className="btn-outline" onClick={refresh}>
        Retry
      </button>
    </p>
  ) : !data ? (
    <p role="status">Loading…</p>
  ) : null;
  return { data, status, refresh };
}

export function QR({ value }: { value: string }) {
  const [url, setUrl] = useState("");
  useEffect(() => {
    let active = true;
    QRCode.toDataURL(value, { width: 240, margin: 3 }).then((x) => {
      if (active) setUrl(x);
    });
    return () => {
      active = false;
    };
  }, [value]);
  // eslint-disable-next-line @next/next/no-img-element
  return url ? <img src={url} alt="QR code" className="w-48 rounded-xl border border-border" /> : null;
}

export function Scan({ prefix, onRead }: { prefix: string; onRead: (id: string) => void }) {
  const [error, setError] = useState("");
  async function read(file: File) {
    try {
      setError("");
      const { default: decode } = await import("jsqr");
      const photo = await createImageBitmap(file);
      const scale = Math.min(1, 1500 / Math.max(photo.width, photo.height));
      const canvas = document.createElement("canvas");
      canvas.width = photo.width * scale;
      canvas.height = photo.height * scale;
      const ctx = canvas.getContext("2d")!;
      ctx.drawImage(photo, 0, 0, canvas.width, canvas.height);
      photo.close();
      const code = decode(ctx.getImageData(0, 0, canvas.width, canvas.height).data, canvas.width, canvas.height);
      if (!code?.data.startsWith(prefix)) throw new Error("Choose a clear photo of the correct QR code.");
      const id = code.data.slice(prefix.length);
      if (!/^[a-f0-9-]{36}$/i.test(id)) throw new Error("Invalid QR code.");
      onRead(id);
    } catch (e) {
      setError(problem(e));
    }
  }
  return (
    <div>
      <label className="label">
        Scan QR from camera or image
        <input
          type="file"
          className="input"
          accept="image/*"
          onChange={(e) => {
            const file = e.target.files?.[0];
            if (file) void read(file);
            e.target.value = "";
          }}
        />
      </label>
      {error && <p role="alert">{error}</p>}
    </div>
  );
}

export function Share({ kind, id }: { kind: "ride" | "parcel"; id: string }) {
  const { run, api, busy, message } = useTask();
  const [url, setUrl] = useState("");
  function change(revoke: boolean) {
    void run(async () => {
      const link = await api.post<{ key: string | null }>("plus/share/" + kind + "/" + id + "?revoke=" + revoke);
      setUrl(link.key ? window.location.origin + "/track#" + link.key : "");
      return link.key ? "New link ready. Previous links have expired." : "Access revoked.";
    });
  }
  return (
    <div className="space-y-2 text-sm">
      <div className={row}>
        <button type="button" className="btn-outline" disabled={busy} onClick={() => change(false)}>
          Share {kind} · {kind === "parcel" ? "48h" : "6h"}
        </button>
        <button type="button" className="font-medium text-brand" disabled={busy} onClick={() => change(true)}>
          Revoke link
        </button>
      </div>
      {url && (
        <>
          <input
            className="input"
            aria-label="Private tracking link"
            value={url}
            readOnly
            onClick={(e) => e.currentTarget.select()}
          />
          <button
            type="button"
            className="btn-outline"
            onClick={() =>
              run(async () => {
                await navigator.clipboard.writeText(url);
                return "Copied.";
              })
            }
          >
            Copy private link
          </button>
          <p>
            Anyone with this link can view progress and shared location
            {kind === "parcel" ? " and choose a delivery window" : ""}.
          </p>
        </>
      )}
      {message}
    </div>
  );
}
