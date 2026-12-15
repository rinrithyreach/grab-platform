"use client";

/**
 * The header's drop-downs (settings, notifications, cart preview, account) share one
 * "open" slot, so opening one — by click, hover or keyboard — closes whichever was open.
 */
import { useCallback, useEffect, useId, useSyncExternalStore } from "react";

let openMenu: string | null = null;
const listeners = new Set<() => void>();
const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l); }; };

function change(next: string | null) {
  if (next === openMenu) return;
  openMenu = next;
  listeners.forEach((l) => l());
}

/** Like useState(false), but at most one header menu is open at a time. */
export function useHeaderMenu(): [open: boolean, setOpen: (open: boolean) => void] {
  const id = useId();
  const open = useSyncExternalStore(subscribe, () => openMenu === id, () => false);
  // Closing only affects this menu: a late close must not shut the one that replaced it.
  const setOpen = useCallback((next: boolean) => {
    if (next) change(id);
    else if (openMenu === id) change(null);
  }, [id]);
  useEffect(() => () => setOpen(false), [setOpen]);
  return [open, setOpen];
}
