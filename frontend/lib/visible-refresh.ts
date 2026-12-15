/** Refresh a mounted view on a timer, and catch up when the user returns or reconnects. */
export function refreshWhileVisible(read: (signal: AbortSignal) => Promise<void>, intervalMs = 5000) {
  const controller = new AbortController();
  let busy = false;
  let pending = false;
  async function refresh() {
    if (busy || controller.signal.aborted) return;
    busy = true;
    try { await read(controller.signal); }
    finally {
      busy = false;
      if (pending) { pending = false; visible(); }
    }
  }
  const visible = () => { if (document.visibilityState !== "hidden") void refresh(); };
  const changed = () => { if (busy) pending = true; else visible(); };
  window.addEventListener("grab:changed", changed);
  void refresh();
  const timer = setInterval(visible, intervalMs);
  document.addEventListener("visibilitychange", visible);
  window.addEventListener("focus", visible);
  window.addEventListener("online", visible);
  return () => {
    controller.abort();
    clearInterval(timer);
    window.removeEventListener("grab:changed", changed);
    document.removeEventListener("visibilitychange", visible);
    window.removeEventListener("focus", visible);
    window.removeEventListener("online", visible);
  };
}
