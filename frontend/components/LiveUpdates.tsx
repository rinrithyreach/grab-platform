"use client";

import { useEffect } from "react";
import { useAuth } from "@/lib/auth";

export default function LiveUpdates() {
  const { user, api } = useAuth();
  const owner = user?.id;
  useEffect(() => {
    if (!owner) return;
    let active = true;
    let retry: ReturnType<typeof setTimeout>;
    let refresh: ReturnType<typeof setTimeout>;
    let connection: import("@microsoft/signalr").HubConnection | undefined;
    const changed = () => {
      clearTimeout(refresh);
      refresh = setTimeout(() => {
        if (active && api.getSession()?.user.id === owner) window.dispatchEvent(new Event("grab:changed"));
      }, 80);
    };
    async function start() {
      if (!active) return;
      try {
        const { HubConnectionBuilder, HttpTransportType, LogLevel } = await import("@microsoft/signalr");
        if (!active) return;
        const base = (process.env.NEXT_PUBLIC_API_URL || "/backend").replace(/\/$/, "");
        // Long polling keeps credentials in the Authorization header and works through the Next rewrite.
        connection = new HubConnectionBuilder().withUrl(base + "/api/live", {
          transport: HttpTransportType.LongPolling, withCredentials: false,
          accessTokenFactory: () => {
            const session = api.getSession();
            return session && session.user.id === owner ? session.accessToken : "";
          },
        }).configureLogging(LogLevel.None).withAutomaticReconnect().build();
        connection.on("Changed", changed);
        connection.on("NearbyJob", (id: string) => {
          if (active && api.getSession()?.user.id === owner)
            window.dispatchEvent(new CustomEvent("grab:offer", { detail: id }));
          changed();
        });
        connection.onreconnected(changed);
        connection.onclose(() => { if (active) retry = setTimeout(start, 15000); });
        await connection.start();
        if (active) changed();
      } catch {
        if (active) retry = setTimeout(start, 15000);
      }
    }
    void start();
    return () => {
      active = false;
      clearTimeout(retry);
      clearTimeout(refresh);
      void connection?.stop();
    };
  }, [api, owner]);
  return null;
}
