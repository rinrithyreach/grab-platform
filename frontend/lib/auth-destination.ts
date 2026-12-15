/** Pages a customer may return to after signing in (never an outside URL). */
export const CUSTOMER_RETURN_PAGES = ["/ride", "/rides", "/cart", "/orders", "/express/send", "/deliveries", "/groups"] as const;
export function groupPath(value: string) {
  return /^\/groups\?(?:id|store)=[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value);
}
export type CustomerReturnPage = (typeof CUSTOMER_RETURN_PAGES)[number];

/** Only local, supported destinations can be used after a sign-in or registration. */
export function authDestination(role: string, search: string): string {
  if (role === "Admin") return "/admin";
  if (role === "Driver") return "/driver";
  if (role === "Merchant") return "/merchant";
  const next = new URLSearchParams(search).get("next");
  if (next && groupPath(next)) return next;
  return (CUSTOMER_RETURN_PAGES as readonly (string | null)[]).includes(next) ? next! : "/";
}
