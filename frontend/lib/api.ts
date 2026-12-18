/** Browser API client. The client itself keeps the access token in memory; lib/auth.tsx
 * saves it to sessionStorage (cleared when the tab closes) so a page refresh keeps you logged in.
 * Never put a JWT signing key in NEXT_PUBLIC_ variables.
 */
import type { AdminOverview, AdminPage, AdminResource } from "./admin";
import type { Currency } from "./currency";
import type { Promotion, PromotionTarget, SavePromotion } from "./promotion-rules";
import type { CategoryService, ProductCategory, SaveCategory } from "./category-types";
import type { AdminActivity, AdminProfile, AdminRoles, AdminSettings, AdminTeamMember, CreateAdmin, CreateUser, PlatformSettings, SaveAdminProfile, SaveAdminRole } from "./admin-settings";
export type Role = "Customer" | "Driver" | "Admin" | "Merchant";
export type RideStatus = "Pending" | "Accepted" | "InProgress" | "Completed" | "Cancelled";
export interface User { id: string; fullName: string; phoneNumber: string; role: Role; avatarUrl?: string | null }
/** `refreshExpiresAt`: present when the server also issued a renewable sign-in cookie (HttpOnly). */
export interface AuthResponse { accessToken: string; expiresAt: string; user: User; refreshExpiresAt?: string }
export interface RegisterRequest { phoneNumber: string; password: string }
export interface AccountData { version: number; data: Record<string, object> }
// SQL already persists shopping data in grab-shop-v1. Keep that wire format
// compatible with running APIs and retain separate cart stores in the browser.
function toAccountSnapshot(snapshot: AccountData): AccountData {
  const { "grab-partner-cart-v1": partnerCart, ...data } = snapshot.data;
  if (!partnerCart) return snapshot;
  data["grab-shop-v1"] = { ...data["grab-shop-v1"], partnerCart };
  return { version: snapshot.version, data };
}
function fromAccountSnapshot(snapshot: AccountData): AccountData {
  const shop = snapshot.data["grab-shop-v1"];
  if (!shop || !("partnerCart" in shop)) return snapshot;
  const { partnerCart, ...food } = shop;
  const data = { ...snapshot.data };
  if (Object.keys(food).length) data["grab-shop-v1"] = food;
  else delete data["grab-shop-v1"];
  if (partnerCart && typeof partnerCart === "object" && !Array.isArray(partnerCart)) data["grab-partner-cart-v1"] = partnerCart;
  return { version: snapshot.version, data };
}
export interface StoreReview { id: string; storeId: string; name: string; rating: number; comment: string; createdAt: string }
export type MerchantServiceKind = "GrabRide" | "GrabFood" | "GrabExpress";
export type RideVehicleType = "Motorcycle" | "Rickshaw" | "Classic";
export interface MerchantProfileRequest {
  service: MerchantServiceKind; businessName: string; ownerName: string; contactPhone: string;
  email: string | null; address: string; city: string; category: string; description: string; openingHours: string;
  motorcycleLicensePlate?: string | null;
  vehicleType?: RideVehicleType | null;
}
export interface RideMerchantRegistrationProfile {
  service: "GrabRide"; ownerName: string; address: string; motorcycleLicensePlate: string;
  openingHours: string;
  vehicleType: RideVehicleType;
}
export type Vehicle = "Motorcycle" | "Rickshaw" | "Car";
export type Variant = { id: string; name: string; stock: number; price: number };
export interface MerchantProfile extends MerchantProfileRequest { pickupLatitude?: number | null; pickupLongitude?: number | null; isOpen?: boolean; pausedUntil?: string | null; courierVehicle?: Vehicle; id: string; approval?: string; approvalNote?: string | null }
export type MerchantPublic = Omit<MerchantProfile, "ownerName" | "motorcycleLicensePlate">;
export interface ProductAddOn { id: string; name: string; price: number; group?: string | null }
export interface MerchantListingRequest {
  addOns?: ProductAddOn[];
  lowStockThreshold?: number;
  gallery?: string[];
  choices?: (Omit<Variant, "id"> & { id?: string; originalStock?: number })[];
  title: string; description: string; price: number; imageId: string; isPublished: boolean; showInSlideshow: boolean;
  categoryId?: string | null;
  stock?: number | null;
  originalStock?: number | null;
}
export interface MerchantListing extends MerchantListingRequest { id: string; imageUrl: string; updatedAt: string }
export interface MerchantOffer { addOns?: ProductAddOn[]; choices?: Variant[]; gallery?: string[]; cartKey?: string; id: string; title: string; description: string; price: number; imageUrl: string; merchant: MerchantPublic; categoryId?: string | null; stock?: number | null }
export interface MerchantSales {
  days: { date: string; orders: number; netSales: number }[];
  products: { listingId: string; title: string; units: number; grossSales: number }[];
  discounts: number;
}
export interface ParcelStop {
  windowStart?: string; windowEnd?: string; pickupScan?: string; dropScan?: string;
  address: string; latitude: number; longitude: number; recipientName: string; recipientPhone: string;
  description: string; weightKg: number; parcelSize: "Documents" | "Small" | "Medium" | "Large"; codAmount: number;
}
export interface ParcelRequest {
  vehicleType?: Vehicle; insuranceTier?: "Basic" | "Standard" | "Premium";
  pickupName: string; pickupPhone: string; pickupAddress: string; pickupLatitude: number; pickupLongitude: number;
  stops: ParcelStop[]; serviceType: "Instant" | "Scheduled" | "SameDay"; scheduledPickupAt: string | null;
  prohibitedItemsAcknowledged: boolean; requireDeliveryPin: boolean;
}
export interface ParcelQuote { codFee?: number; insuranceFare?: number; codAmount?: number;
  totalFare: number; distanceKm: number; etaMinutes: number; expiresAt: string;
}
export interface ParcelDelivery extends Omit<ParcelRequest, "stops" | "prohibitedItemsAcknowledged" | "requireDeliveryPin"> {
  id: string; createdAt: string; updatedAt: string; totalFare: number; courierName: string | null; courierPhone: string | null;
  pickupProofPhotoId?: string | null;
  courierLocation: RideDriverLocation | null;
  status: "Pending" | "Scheduled" | "Accepted" | "PickedUp" | "InTransit" | "Delivered" | "Failed" | "Cancelled";
  stops: (ParcelStop & { id: string; status: "Pending" | "Failed" | "Delivered" | "Returned"; codCollected: boolean; codPaidOut?: boolean; codReturned?: boolean; failureReason: string | null; proofPhotoId?: string | null; requiresPin: boolean; deliveryPin: string | null })[];
}
export interface CourierInbox {
  activeDelivery: ParcelDelivery | null;
  requests: { id: string; vehicleType?: Vehicle; codAmount?: number; pickupAddress: string; dropoffAddresses: string[]; totalWeightKg: number; totalFare: number; scheduledPickupAt: string | null }[];
}
export interface MerchantDashboard { profile: MerchantProfile; listings: MerchantListing[] }
export interface RideMerchantArea { id: string; name: string; address: string; openingHours: string; vehicleType: RideVehicleType }
export interface MerchantStorefront { merchant: MerchantPublic; listings: MerchantOffer[] }
export interface AssistantStatus { available: boolean; model: string }
export interface AssistantChatMessage { role: "user" | "assistant"; text: string }
/** Products are current store data for the cards the assistant chose; refused = declined by a safety check. */
export interface AssistantChatReply { message: string; products: MerchantOffer[]; refused: boolean }
export type StorePromotionKind = "amount" | "percent" | "freeDelivery" | "buyGetFree";
/** A store-wide automatic deal (no code), as shown on a store card. */
export interface StorePromotion { kind: StorePromotionKind; value: number; buyQuantity: number; freeQuantity: number; firstOrderOnly: boolean; minSubtotal: number }
/** A store card: rating is the average of visible reviews, null until the first one. */
export interface MerchantStore { merchant: MerchantPublic; coverUrl: string; listings: number; fromPrice: number; rating: number | null; reviews: number; promotions: StorePromotion[] }
/** Pending → Accepted → OnTheWay → Delivered; Rejected (by the store) or Cancelled (by the customer) end it early. */
export type MerchantOrderStatus = "Pending" | "Accepted" | "OnTheWay" | "Delivered" | "Rejected" | "Cancelled";
export type OrderPaymentMethod = "Cash" | "Card" | "Wallet";
export interface PlaceOrderRequest {
  collect?: boolean; branchId?: string; bestCode?: boolean;
  scheduledFor?: string; usePoints?: boolean; deliveryLatitude?: number; deliveryLongitude?: number;
  merchantId: string; items: { listingId: string; choiceId?: string; addOnIds?: string[]; quantity: number }[];
  deliveryAddress: string; note: string; paymentMethod: OrderPaymentMethod;
  promoCode?: string;
  expectedTotal?: number;
  /** Which currency the customer hands over (prices stay in USD). Defaults to USD. */
  currency?: Currency;
}
export interface OrderQuote { distanceKm?: number | null; etaMinutes?: number | null; subtotal: number; discount: number; codeDiscount: number; deliveryFee: number; total: number; promoCode: string | null; promotionNames: string[] }
export interface MerchantOrderItem { lineId?: string; addOns?: ProductAddOn[]; choiceId?: string; listingId: string; title: string; unitPrice: number; quantity: number; lineTotal: number }
export interface MultiCheckout {
  stores: Pick<PlaceOrderRequest, "merchantId" | "items" | "expectedTotal">[];
  deliveryLatitude?: number; deliveryLongitude?: number; deliveryAddress?: string; note?: string;
}
export type StoreQuote = Pick<MerchantOrder, "merchantId" | "merchantName" | "subtotal" | "items" | "discount" | "deliveryFee" | "total" | "distanceKm">;
export interface FoodProgress { collect?: boolean; planId?: string | null; refundAmount?: number | null;
  arrival?: { at: string; gps: boolean; samples: number; conditions: boolean } | null;
  estimatedReadyAt?: string | null; readyAt?: string | null; estimatedDeliveryAt?: string | null;
  requiresPin?: boolean; distanceKm?: number | null; expired?: boolean;
}
export interface MerchantOrder extends FoodProgress {
  checkoutId?: string | null;
  deliveryPin?: string | null; deliveryLatitude?: number | null; deliveryLongitude?: number | null;
  scheduledFor?: string | null; deliveryIssue?: string | null; pointsSpent?: number;
  driverRequested?: boolean; driverId?: string | null; driverLocation?: RideDriverLocation | null;
  refundStatus?: string | null; refundResponse?: string | null;
  id: string; merchantId: string; merchantName: string; service: MerchantServiceKind; status: MerchantOrderStatus;
  paymentMethod: OrderPaymentMethod; items: MerchantOrderItem[]; subtotal: number; deliveryFee: number; total: number;
  discount?: number; codeDiscount?: number; promoCode?: string | null;
  deliveryAddress: string; note: string; createdAt: string; updatedAt: string;
  /** Contact details for the fulfilling merchant and the guest's private receipt. */
  customerName: string | null; customerPhone: string | null;
  /** Payment currency; older API versions omit it (= USD). */
  currency?: Currency; exchangeRate?: number; totalKhr?: number;
}
export interface BookRideRequest {
  verifyPickup?: boolean;
  scheduledFor?: string | null;
  pickupLocation: string; destination: string; pickupLatitude: number; pickupLongitude: number;
  destinationLatitude: number; destinationLongitude: number; vehicleType?: RideVehicleType;
}
export interface Ride extends BookRideRequest {
  arrivalAt?: string | null;
  pickupPin?: string | null; nextStop?: {name:string;lat:number;lng:number} | null;
  needsPin?: boolean; waypoints?: string | null; shared?: boolean;
  expired?: boolean;
  reviewed?: boolean;
  vehicleType: RideVehicleType;
  /** Null for a guest ride. */
  id: string; customerId: string | null; driverId: string | null; fare: number; pricingMode: string;
  status: RideStatus; createdAt: string; completedAt: string | null;
  merchantId?: string | null; merchantName?: string | null;
  driverLocation?: RideDriverLocation | null;
  acceptedAt?: string | null; arrivedAt?: string | null;
  /** Customer, Guest, Driver, Merchant, Admin or System. */
  cancelledBy?: string | null; cancelReason?: string | null; cancelledAt?: string | null;
  /** A late-cancellation or no-show fee. Charged = paid from the wallet, Due = not yet collected, Carried = added to a later fare. */
  cancellationFee?: number | null; feeStatus?: "Charged" | "Due" | "Carried" | null;
  /** Earlier unpaid cancellation fees collected with this fare. */
  carriedFee?: number | null;
}
/** What cancelling costs the passenger now. `code` is pending, grace, scheduled, late, fee, guest, closed or partner. */
export interface RideCancellationQuote {
  fee: number; code: string; message: string; freeUntil: string | null;
  arriveBy: string | null; noShowFrom: string | null; noShowFee: number;
}
export interface EmergencyContact { name: string; phone: string }
export interface EmergencyNumber { name: string; number: string }
export interface SafetyAlertSummary { id: string; status: "Open" | "Acknowledged" | "Resolved"; createdAt: string; handledAt: string | null }
/** `shareKey` is only sent to passengers: the live trip link is theirs to pass on. */
export interface RideSafetyStatus {
  alert: SafetyAlertSummary | null; shareKey: string | null; shareUntil: string | null;
  contact: EmergencyContact | null; numbers: EmergencyNumber[];
}
export interface SosReport { latitude?: number; longitude?: number; accuracy?: number; message?: string }
export interface SafetyPerson { name: string; phone: string | null }
export interface AdminSafetyAlert {
  id: string; rideId: string; reporterRole: "Customer" | "Driver" | "Merchant"; reporter: SafetyPerson; reporterContact: EmergencyContact | null;
  status: SafetyAlertSummary["status"]; message: string | null; latitude: number | null; longitude: number | null; accuracy: number | null;
  createdAt: string; updatedAt: string; handledByName: string | null; handledAt: string | null; note: string | null;
  ride: Ride; passenger: SafetyPerson | null; driver: SafetyPerson | null;
}
export interface RideLocation { latitude: number; longitude: number; accuracy: number | null }
export interface RideDriverLocation extends RideLocation { updatedAt: string }
/** `customerPhone` is only sent for the merchant’s accepted (active) ride. */
export interface MerchantRideRequest { ride: Ride; customerName: string; customerPhone?: string | null }
export interface GuestRideContact { contactName: string; contactPhone: string }
export interface MerchantRideInbox { requests: MerchantRideRequest[]; activeRide: MerchantRideRequest | null }
export interface Driver {
  id: string; fullName: string; vehicleType: string; vehiclePlate: string | null; isAvailable: boolean;
  currentLatitude: number | null; currentLongitude: number | null;
}
export interface Payment { id: string; rideId: string; amount: number; paymentMethod: string; status: string; createdAt: string }
export interface Review { id: string; rideId: string; driverId: string; rating: number; comment: string | null }
/**
 * Home-page slideshow banner, returned by GET /api/banners (public, no login).
 * The backend decides how many banners there are and their order.
 */
/**
 * The SQL wallet uses this contract. The sample catalogue keeps its own demo balance.
 *
 * Contract for the backend (all need login):
 *   POST /api/wallet/topups          body { amount, currency, method: "bakong_khqr" }  -> TopUp (status "pending")
 *        `amount` is the USD credited to the wallet; `currency` ("USD" | "KHR") is what the customer pays in.
 *        The backend generates a KHQR code for `paidAmount` in that currency and returns it in `qr`.
 *   GET  /api/wallet/topups/{id}                                             -> TopUp (latest status)
 *        The backend checks the payment with Bakong (e.g. by the KHQR md5 hash) and, the first
 *        time it sees "paid", credits the user's wallet. Calling it again must not credit twice.
 *   POST /api/wallet/topups/{id}/cancel                                      -> TopUp (live payments remain checkable)
 */
export type TopUpStatus = "pending" | "paid" | "expired" | "failed" | "cancelled";
export interface TopUp {
  demo?: boolean;
  id: string;
  amount: number;          // USD credited to the wallet
  currency: Currency;      // what the customer pays in
  paidAmount?: number;     // in `currency` (riel for KHR); same as amount for USD
  method: "bakong_khqr";
  qr: string;              // the KHQR text; the website draws it as a QR code
  status: TopUpStatus;
  createdAt: string;
  expiresAt: string;       // the QR stops working after this
  paidAt?: string | null;
}

export interface OperationRow { id: string; title: string; body: string; status: string; reply?: string; total?: number; service?: string; createdAt: string }
export type QueueKind = "merchants" | "support" | "refunds";
export interface DailyReport { date: string; bookings: number; completed: number; food: number; shop: number; rides: number; parcels: number; refunds: number }
export interface SupportTicket { id: string; subject: string; message: string; reply: string | null; createdAt: string }
export interface DriverJobs {
  arrivals?: Record<string, FoodProgress["arrival"]>;
  offer?: { id: string; jobId: string; expiresAt: string } | null;
  serverTime?: string;
  batches?: { firstId: string; secondId: string; extraKm: number; savedKm: number; earnings: number }[];
  pickupMinutes?: Record<string, number>;
  pickupKm?: Record<string, number>;
  rider: { rideId: string; name: string; phone: string } | null;
  rides: Ride[]; rideTotal: number; foodTotal: number; isAvailable: boolean; vehicleType: string;
  food: (FoodProgress & { latitude?: number | null; longitude?: number | null; id: string; issue?: string; merchant: string; pickup: string; address: string | null; phone: string | null; cashDue: number; currency: Currency; exchangeRate: number; status: string; assigned: boolean; deliveryFee: number })[];
}
export interface ServerWallet {
  balance: number; demo: boolean;
  pending: { id: string; amount: number; createdAt: string }[];
  txns: { id: string; description: string; amount: number; createdAt: string; kind: string; reference: string }[];
}
export interface FeedbackSummary { rating: number; count: number; recent: { id: string; comment: string; rating: number; createdAt: string }[] }
export interface Banner {
  id: string;
  imageUrl: string;      // full URL of the picture; shown full-width in the home hero, so use wide images (e.g. 1920×520). Edges may be cropped on phones.
  title?: string;        // optional text shown on top of the picture
  subtitle?: string;
  linkUrl?: string;      // optional: where clicking the banner goes, e.g. "/food" or "/store/pizza-lab"
}
/** A homepage banner uploaded in the admin console (Listings & banners). */
export interface AdminBanner {
  id: string;
  imageUrl: string;
  title: string;
  subtitle: string;
  linkUrl: string;
  sortOrder: number;     // lower numbers show first
  isActive: boolean;     // hidden from the homepage when false
  updatedAt: string;
}
/** Text fields sent with a banner upload; the image is optional when editing. */
export interface SaveAdminBanner { title: string; subtitle: string; linkUrl: string; sortOrder: number; isActive: boolean; reason: string }
export interface ApiProblem { title?: string; detail?: string; errors?: Record<string, string[]>; traceId?: string }
export class ApiError extends Error {
  constructor(public status: number, public problem: ApiProblem) {
    super(problem.detail ?? (Object.values(problem.errors ?? {}).flat().join(" ") || problem.title || `Request failed (${status})`));
  }
}
export function createApiClient(baseUrl = process.env.NEXT_PUBLIC_API_URL || "/backend") {
  const origin = baseUrl.replace(/\/$/, "");
  const assetUrl = (url: string) => url.startsWith("/") ? `${origin}${url}` : url;
  const withImage = <T extends { imageUrl: string }>(value: T): T => ({ ...value, imageUrl: assetUrl(value.imageUrl) });
  let session: AuthResponse | null = null;
  let sessionVersion = 0;
  let profileRevision = 0;
  let authAttempt = 0;
  const listeners = new Set<(session: AuthResponse | null) => void>();
  function setSession(next: AuthResponse | null) {
    // Signing out or switching accounts invalidates pending private requests.
    // A renewed token for the same account does not.
    if (session?.user.id !== next?.user.id) sessionVersion++;
    session = next;
    listeners.forEach((listener) => listener(next));
  }
  // ---------- Renewable sign-in ----------
  // The refresh token is an HttpOnly cookie this code never sees. The browser sends it only
  // to the session endpoints, on this site's own origin (the /backend proxy).
  const sessionPath = (() => { try { return new URL(`${origin}/api/auth/session`, "http://localhost").pathname; } catch { return "/api/auth/session"; } })();
  const cookieHeaders = { "X-Requested-With": "XMLHttpRequest", "X-Auth-Cookie-Path": sessionPath };
  const renewable = (s: AuthResponse | null): s is AuthResponse => !!s?.refreshExpiresAt && Date.parse(s.refreshExpiresAt) > Date.now();
  const expired = (s: AuthResponse) => Date.parse(s.expiresAt) <= Date.now();
  let renewal: Promise<boolean> | null = null;
  function sessionCall(action: "refresh" | "resume" | "logout", userId?: string) {
    return fetch(`${origin}/api/auth/session/${action}`, {
      method: "POST", cache: "no-store", credentials: "same-origin", redirect: "error", referrerPolicy: "no-referrer",
      signal: AbortSignal.timeout(12000),
      headers: { "Content-Type": "application/json", ...cookieHeaders },
      body: JSON.stringify(userId ? { userId } : {}),
    });
  }
  /** Gets a new access token for the current account. Parallel callers share one attempt. */
  function renew(): Promise<boolean> {
    const current = session;
    if (!renewable(current)) return Promise.resolve(false);
    if (renewal) return renewal;
    const version = sessionVersion;
    renewal = (async () => {
      try {
        const response = await sessionCall("refresh", current.user.id);
        const same = () => version === sessionVersion && session?.user.id === current.user.id;
        if (!response.ok) {
          // The sign-in can no longer be renewed: keep the token until it expires, then sign out.
          if (same() && (response.status === 401 || response.status === 400)) setSession(expired(current) ? null : { ...current, refreshExpiresAt: undefined });
          return false;
        }
        const next = await response.json() as AuthResponse;
        if (!same() || next?.user?.id !== current.user.id || typeof next.accessToken !== "string") return false;
        setSession(next);
        return true;
      } catch { return false; } // offline: keep the current token; a later request tries again
      finally { renewal = null; }
    })();
    return renewal;
  }
  const attempts = new Map<string,string>();
  // Keep only a digest and a random request ID. A lost response can be retried across a reload.
  async function submission(path: string, body: unknown, owner: string) {
    const raw = JSON.stringify([owner,path,body]);
    const sha = globalThis.crypto?.subtle;
    const digest = sha ? Array.from(new Uint8Array(await sha.digest("SHA-256",new TextEncoder().encode(raw)))).join("-") : raw;
    const key = "booking-attempt-" + digest;
    let id = attempts.get(key);
    if (sha) try {
      const saved = JSON.parse(sessionStorage.getItem(key) || "null");
      if (saved?.until > Date.now()) id = saved.id;
    } catch { /* Memory still protects retries in the same tab. */ }
    if (!id) {
      id = crypto.randomUUID?.() ?? Array.from(crypto.getRandomValues(new Uint8Array(16)),n => n.toString(16).padStart(2,"0")).join("");
      attempts.set(key,id);
      if (sha) try { sessionStorage.setItem(key,JSON.stringify({id, until: Date.now()+86400000})); } catch {}
    }
    return { id, clear() { attempts.delete(key); if (sha) try { sessionStorage.removeItem(key); } catch {} } };
  }
  /** `cookies`: sign-in responses set the HttpOnly renewal cookie, so they must not omit credentials. */
  async function request<T>(path: string, method = "GET", body?: unknown, signal?: AbortSignal, authenticated = true, extraHeaders?: Record<string, string>, cookies = false, retried = false): Promise<T> {
    // Renew a minute early so a request does not start with a token about to expire.
    if (authenticated && renewable(session) && Date.parse(session.expiresAt) - Date.now() < 60_000) await renew();
    if (session && expired(session)) setSession(null);
    const requestToken = authenticated ? session?.accessToken : undefined;
    const version = sessionVersion;
    const timeout = AbortSignal.timeout(12000);
    const multipart = typeof FormData !== "undefined" && body instanceof FormData;
    const attempt = method === "POST" && /^\/api\/(?:(?:rides|orders)(?:\/guest)?|orders\/multi|deliveries|wallet\/topups|plus\/(?:pay|trips|meals))$/.test(path)
      ? await submission(path,body,authenticated ? session?.user.id ?? "anon" : "guest") : null;
    const response = await fetch(`${baseUrl.replace(/\/$/, "")}${path}`, {
      method, signal: signal ? AbortSignal.any([signal, timeout]) : timeout, cache: "no-store", credentials: cookies ? "same-origin" : "omit",
      redirect: "error", referrerPolicy: "no-referrer",
      headers: { ...(body === undefined || multipart ? {} : { "Content-Type": "application/json" }),
        ...(attempt ? { "Idempotency-Key":attempt.id } : {}),
        ...(cookies ? cookieHeaders : {}),
        ...extraHeaders,
        ...(requestToken ? { Authorization: `Bearer ${requestToken}` } : {}) },
      body: body === undefined ? undefined : multipart ? body as FormData : JSON.stringify(body),
    });
    if (!response.ok) {
      // A rejected token is checked before the request runs, so renewing and retrying once is safe.
      if (authenticated && response.status === 401 && requestToken && !retried && session?.accessToken === requestToken && await renew())
        return request<T>(path, method, body, signal, authenticated, extraHeaders, cookies, true);
      if (authenticated && response.status === 401 && session?.accessToken === requestToken) setSession(null);
      const payload: unknown = await response.json().catch(() => null);
      const problem = payload && typeof payload === "object" ? payload as ApiProblem : { title: response.statusText };
      throw new ApiError(response.status, problem);
    }
    const result = await response.json() as T;
    attempt?.clear();
    // Do not render private data from a request made before logout/account switching.
    if (authenticated && requestToken && version !== sessionVersion)
      throw new DOMException("The account changed while the request was pending.", "AbortError");
    return result;
  }
  async function authenticate(path: string, body: unknown) {
    const attempt = ++authAttempt;
    const version = sessionVersion;
    const result = await request<AuthResponse>(path, "POST", body, undefined, false, undefined, true);
    if (attempt !== authAttempt || version !== sessionVersion)
      throw new DOMException("This sign-in attempt was cancelled.", "AbortError");
    setSession(result);
    return result.user;
  }
  async function changeAdminAccount(path: string, method: string, body?: unknown) {
    const token = session?.accessToken;
    // Security changes end the old renewable sign-in; the response carries a new cookie.
    const result = await request<{ profile: AdminProfile; session: AuthResponse }>(path, method, body, undefined, true, undefined, true);
    if (session?.accessToken === token && session?.user.id === result.session.user.id) setSession(result.session);
    return result.profile;
  }
  return {
    read: <T,>(path: string, signal?: AbortSignal) => request<T>("/api/" + path, "GET", undefined, signal),
    post: <T = {saved: boolean},>(path: string, body?: unknown) => request<T>("/api/" + path, "POST", body),
    productPhoto: (id: string) => assetUrl("/api/merchant-images/" + encodeURIComponent(id)),
    orderHistory: (query: string, signal: AbortSignal) => request<{ orders: MerchantOrder[]; page: number; pageSize: number; total: number; pending: number }>(`/api/order-history?${query}`, "GET", undefined, signal),
    searchOffers: (query: string, signal: AbortSignal) => request<MerchantOffer[]>(`/api/merchants/offers?search=${encodeURIComponent(query)}`, "GET", undefined, signal, false),
    resetPassword: (phoneNumber: string, code: string, newPassword: string) => request("/api/auth/reset-password", "POST", { phoneNumber, code, newPassword }, undefined, false),
    changePassword: (currentPassword: string, newPassword: string) => request("/api/auth/password", "POST", { currentPassword, newPassword }),
    backupCode: (currentPassword: string) => request<{ code: string; expiresAt: string }>("/api/auth/recovery-code", "POST", { currentPassword }),
    assist: (phoneNumber: string, reason: string) => request<{ code: string; expiresAt: string }>("/api/auth/assisted-reset", "POST", { phoneNumber, reason }),
    tickets: (signal?: AbortSignal) => request<SupportTicket[]>("/api/support", "GET", undefined, signal),
    openTicket: (subject: string, message: string) => request("/api/support", "POST", { subject, message }),
    queue: (kind: QueueKind, signal: AbortSignal, page = 1) => request<OperationRow[]>(`/api/admin/operations/${kind}?page=${page}`, "GET", undefined, signal),
    decide: (kind: QueueKind, id: string, action: string, reason: string) => request(`/api/admin/operations/${kind}/${encodeURIComponent(id)}`, "POST", { action, reason }),
    trends: (days: number, signal: AbortSignal) => request<DailyReport[]>(`/api/admin/operations/analytics/daily?days=${days}`, "GET", undefined, signal),
    serverWallet: (signal?: AbortSignal) => request<ServerWallet>("/api/wallet", "GET", undefined, signal),
    simulateTopUp: (id: string) => request<TopUp>(`/api/wallet/topups/${encodeURIComponent(id)}/simulate`, "POST"),
    refund: (id: string, reason: string, lineId?: string) => request(`/api/orders/${encodeURIComponent(id)}/refund`, "POST", { reason, ...(lineId && {lineId}) }),
    feedback: (merchantId: string, listingId: string | undefined, signal: AbortSignal) =>
      request<FeedbackSummary>(`/api/feedback/${encodeURIComponent(merchantId)}${listingId ? "?listingId=" + encodeURIComponent(listingId) : ""}`, "GET", undefined, signal, false),
    myFeedback: (orderId: string, signal: AbortSignal) => request<(string | null)[]>(`/api/feedback/orders/${encodeURIComponent(orderId)}/mine`, "GET", undefined, signal),
    addFeedback: (body: { orderId?: string; rideId?: string; listingId?: string; rating: number; comment?: string }) => request("/api/feedback", "POST", body),
    driverVehicles: (signal: AbortSignal) => request<RideVehicleType[]>("/api/driver-jobs/vehicles", "GET", undefined, signal, false),
    driverJobs: (signal: AbortSignal) => request<DriverJobs>("/api/driver-jobs", "GET", undefined, signal),
    foodJob: (id: string, step: "request" | "claim" | "pickup" | "deliver", deliveryPin?: string) => request(`/api/driver-jobs/${encodeURIComponent(id)}/${step}`, "POST", deliveryPin ? { deliveryPin } : undefined),
    updateFoodLocation: (id: string, location: RideLocation | null, signal?: AbortSignal) =>
      request(`/api/driver-jobs/${encodeURIComponent(id)}/location`, location ? "PATCH" : "DELETE", location ?? undefined, signal),
    platformSettings: (signal?: AbortSignal) => request<PlatformSettings>("/api/platform/settings", "GET", undefined, signal, false),
    adminSettings: (signal?: AbortSignal) => request<AdminSettings>("/api/admin/settings", "GET", undefined, signal),
    saveAdminSettings: (body: PlatformSettings & { version: string; reason: string }) => request<AdminSettings>("/api/admin/settings", "PATCH", body),
    adminProfile: (signal?: AbortSignal) => request<AdminProfile>("/api/admin/profile", "GET", undefined, signal),
    saveAdminProfile: (body: SaveAdminProfile) => changeAdminAccount("/api/admin/profile", "PATCH", body),
    changeAdminPassword: (body: { currentPassword: string; newPassword: string; confirmPassword: string }) => changeAdminAccount("/api/admin/profile/password", "POST", body),
    revokeAdminSessions: () => changeAdminAccount("/api/admin/profile/revoke-sessions", "POST"),
    uploadAdminAvatar: (file: File) => { const form = new FormData(); form.append("file", file); return request<AdminProfile>("/api/admin/profile/avatar", "POST", form); },
    removeAdminAvatar: () => request<AdminProfile>("/api/admin/profile/avatar", "DELETE"),
    adminActivity: (signal?: AbortSignal) => request<AdminActivity[]>("/api/admin/profile/activity", "GET", undefined, signal),
    adminTeam: (signal?: AbortSignal) => request<AdminTeamMember[]>("/api/admin/team", "GET", undefined, signal),
    createAdmin: (body: CreateAdmin) => request<{ id: string }>("/api/admin/team", "POST", body),
    setAdminStatus: (id: string, isActive: boolean, reason: string) => request<{ saved: boolean }>(`/api/admin/team/${encodeURIComponent(id)}`, "PATCH", { isActive, reason }),
    setAdminRole: (id: string, adminRoleId: string | null, reason: string) => request<{ saved: boolean }>(`/api/admin/team/${encodeURIComponent(id)}/role`, "PATCH", { adminRoleId, reason }),
    adminRoles: (signal?: AbortSignal) => request<AdminRoles>("/api/admin/roles", "GET", undefined, signal),
    createAdminRole: (body: SaveAdminRole) => request<{ id: string }>("/api/admin/roles", "POST", body),
    updateAdminRole: (id: string, body: SaveAdminRole) => request<{ saved: boolean }>(`/api/admin/roles/${encodeURIComponent(id)}`, "PUT", body),
    deleteAdminRole: (id: string, reason: string) => request<{ saved: boolean }>(`/api/admin/roles/${encodeURIComponent(id)}/delete`, "POST", { reason }),
    adminCreateUser: (body: CreateUser) => request<{ id: string }>("/api/admin/users", "POST", body),
    revokeAdminMemberSessions: (id: string, reason: string) => request<{ saved: boolean }>(`/api/admin/team/${encodeURIComponent(id)}/revoke-sessions`, "POST", { reason }),
    adminLogin: (email: string, password: string) => authenticate("/api/auth/admin/login", { email, password }),
    adminOverview: (signal?: AbortSignal) => request<AdminOverview>("/api/admin/overview", "GET", undefined, signal),
    adminList: (resource: AdminResource, page = 1, search = "", filter = "", signal?: AbortSignal) => request<AdminPage>(`/api/admin/${resource}?${new URLSearchParams({ page: String(page), search, filter })}`, "GET", undefined, signal),
    adminUpdate: (resource: "users" | "merchants" | "listings", id: string, body: unknown) => request<{ saved: boolean }>(`/api/admin/${resource}/${encodeURIComponent(id)}`, "PATCH", body),
    adminAction: (resource: AdminResource, id: string, action: string, reason: string) => request<{ saved: boolean }>(`/api/admin/${resource}/${encodeURIComponent(id)}/actions`, "POST", { action, reason }),
    adminCreateDriver: (body: { userId: string; vehicleType: string; vehiclePlate: string; reason: string }) => request<Driver>("/api/admin/drivers", "POST", body),
    adminBanners: async (signal?: AbortSignal) => (await request<AdminBanner[]>("/api/admin/banners", "GET", undefined, signal)).map(withImage),
    promotions: (signal?: AbortSignal) => request<Promotion[]>("/api/promotions", "GET", undefined, signal),
    adminPromotions: (signal?: AbortSignal) => request<Promotion[]>("/api/admin/promotions", "GET", undefined, signal),
    categories: (service?: CategoryService, signal?: AbortSignal) => request<ProductCategory[]>(`/api/categories${service ? `?service=${encodeURIComponent(service)}` : ""}`, "GET", undefined, signal),
    adminCategories: (signal?: AbortSignal) => request<ProductCategory[]>("/api/admin/categories", "GET", undefined, signal),
    adminSaveCategory: (body: SaveCategory, id?: string) => request<{ id?: string }>(id ? `/api/admin/categories/${encodeURIComponent(id)}` : "/api/admin/categories", id ? "PUT" : "POST", body),
    adminDeleteCategory: (id: string, reason: string) => request<{ saved: boolean }>(`/api/admin/categories/${encodeURIComponent(id)}?${new URLSearchParams({ reason })}`, "DELETE"),
    adminPromotionTargets: (signal?: AbortSignal) => request<PromotionTarget[]>("/api/admin/promotions/targets", "GET", undefined, signal),
    adminSavePromotion: (body: SavePromotion, id?: string) => request<{ id?: string }>(id ? `/api/admin/promotions/${encodeURIComponent(id)}` : "/api/admin/promotions", id ? "PUT" : "POST", body),
    adminDeletePromotion: (id: string, reason: string) => request<{ saved: boolean }>(`/api/admin/promotions/${encodeURIComponent(id)}?${new URLSearchParams({ reason })}`, "DELETE"),
    quoteOrder: (body: Pick<PlaceOrderRequest, "merchantId" | "items" | "promoCode" | "scheduledFor" | "usePoints" | "deliveryLatitude" | "deliveryLongitude" | "collect" | "branchId" | "bestCode">, signal?: AbortSignal) => request<OrderQuote>("/api/orders/quote", "POST", body, signal),
    /** Creates a banner when `id` is omitted (image required), otherwise updates it (image optional). */
    adminSaveBanner: (body: SaveAdminBanner, image: File | null, id?: string) => {
      const form = new FormData();
      Object.entries(body).forEach(([key, value]) => form.append(key, String(value)));
      if (image) form.append("image", image);
      return id ? request<{ saved: boolean }>(`/api/admin/banners/${encodeURIComponent(id)}`, "PATCH", form)
        : request<{ id: string }>("/api/admin/banners", "POST", form);
    },
    adminDeleteBanner: (id: string, reason: string) => request<{ saved: boolean }>(`/api/admin/banners/${encodeURIComponent(id)}?${new URLSearchParams({ reason })}`, "DELETE"),
    register: (body: RegisterRequest) => authenticate("/api/auth/register", body),
    accountData: async (signal?: AbortSignal) => fromAccountSnapshot(await request<AccountData>("/api/account-data", "GET", undefined, signal)),
    saveAccountData: async (body: AccountData, signal?: AbortSignal) => fromAccountSnapshot(await request<AccountData>("/api/account-data", "PATCH", toAccountSnapshot(body), signal)),
    storeReviews: (signal?: AbortSignal) => request<StoreReview[]>("/api/store-reviews", "GET", undefined, signal),
    login: (phoneNumber: string, password: string) => authenticate("/api/auth/login", { phoneNumber, password }),
    merchantRegister: (body: RegisterRequest & { profile: MerchantProfileRequest | RideMerchantRegistrationProfile }) => authenticate("/api/merchants/register", body),
    merchantLogin: (phoneNumber: string, password: string) => authenticate("/api/merchants/login", { phoneNumber, password }),
    rideMerchantAreas: (page = 1, signal?: AbortSignal) => request<RideMerchantArea[]>(`/api/merchants/ride-areas?page=${page}`, "GET", undefined, signal),
    merchantRideInbox: (signal?: AbortSignal) => request<MerchantRideInbox>("/api/merchants/ride-requests", "GET", undefined, signal),
    respondMerchantRide: (id: string, accept: boolean) => request<MerchantRideInbox>(`/api/merchants/ride-requests/${encodeURIComponent(id)}/response`, "POST", { accept }),
    merchantSales: (days: number, signal?: AbortSignal) => request<MerchantSales>(`/api/merchants/sales?days=${days}`, "GET", undefined, signal),
    quoteParcel: (body: ParcelRequest, signal?: AbortSignal) => request<ParcelQuote>("/api/deliveries/quote", "POST", body, signal),
    bookParcel: (body: ParcelRequest) => request<ParcelDelivery>("/api/deliveries", "POST", body),
    myParcels: (page: number, signal?: AbortSignal) => request<ParcelDelivery[]>(`/api/deliveries/mine?page=${page}`, "GET", undefined, signal),
    cancelParcel: (id: string) => request<ParcelDelivery>(`/api/deliveries/${encodeURIComponent(id)}/cancel`, "PATCH"),
    courierInbox: (signal?: AbortSignal) => request<CourierInbox>("/api/deliveries/courier/inbox", "GET", undefined, signal),
    acceptParcel: (id: string) => request<ParcelDelivery>(`/api/deliveries/${encodeURIComponent(id)}/accept`, "POST"),
    moveParcel: (id: string, status: "PickedUp" | "InTransit") => request<ParcelDelivery>(`/api/deliveries/${encodeURIComponent(id)}/status`, "PATCH", { status }),
    completeStop: (id: string, stopId: string, body: { status: "Delivered" | "Failed"; failureReason?: string; deliveryPin?: string }) =>
      request<ParcelDelivery>(`/api/deliveries/${encodeURIComponent(id)}/stops/${encodeURIComponent(stopId)}/status`, "PATCH", body),
    collectParcelCash: (id: string, stopId: string) => request<ParcelDelivery>(
      `/api/deliveries/${encodeURIComponent(id)}/stops/${encodeURIComponent(stopId)}/cod/collected`, "POST"),
    updateParcelLocation: (id: string, point: RideLocation | null, signal?: AbortSignal) =>
      request<ParcelDelivery>(`/api/deliveries/${encodeURIComponent(id)}/location`, point ? "PATCH" : "DELETE", point ?? undefined, signal),
    merchantDashboard: async (signal?: AbortSignal) => {
      const data = await request<MerchantDashboard>("/api/merchants/me", "GET", undefined, signal);
      return { ...data, listings: data.listings.map(withImage) };
    },
    updateMerchantProfile: (body: MerchantProfileRequest) => request<MerchantProfile>("/api/merchants/me", "PATCH", body),
    uploadMerchantImage: async (file: File) => {
      const form = new FormData();
      form.append("file", file);
      return withImage(await request<{ id: string; imageUrl: string }>("/api/merchants/images", "POST", form));
    },
    saveMerchantListing: async (body: MerchantListingRequest, id?: string) => withImage(await request<MerchantListing>(
      id ? `/api/merchants/listings/${encodeURIComponent(id)}` : "/api/merchants/listings", id ? "PATCH" : "POST", body)),
    recommendations: async (signal: AbortSignal) => {
      const result = await request<{ personalized: boolean; offers: MerchantOffer[] }>("/api/merchants/recommendations", "GET", undefined, signal);
      return { ...result, offers: result.offers.map(withImage) };
    },
    merchantOffers: async (service?: MerchantServiceKind, page = 1, signal?: AbortSignal, categoryId?: string) =>
      (await request<MerchantOffer[]>(`/api/merchants/offers?page=${page}${service ? `&service=${encodeURIComponent(service)}` : ""}${categoryId ? `&categoryId=${encodeURIComponent(categoryId)}` : ""}`, "GET", undefined, signal)).map(withImage),
    assistantStatus: (signal?: AbortSignal) => request<AssistantStatus>("/api/assistant", "GET", undefined, signal),
    assistantChat: async (body: { messages: AssistantChatMessage[]; lang: "en" | "km" }, signal?: AbortSignal) => {
      const reply = await request<AssistantChatReply>("/api/assistant/chat", "POST", body, signal);
      return { ...reply, products: reply.products.map(withImage) };
    },
    stores: async (service: Exclude<MerchantServiceKind, "GrabRide">, signal?: AbortSignal) =>
      (await request<MerchantStore[]>(`/api/merchants/stores?service=${service}`, "GET", undefined, signal, false)).map((store) => ({ ...store, coverUrl: assetUrl(store.coverUrl) })),
    merchantStorefront: async (id: string, signal?: AbortSignal) => {
      const data = await request<MerchantStorefront>(`/api/merchants/${encodeURIComponent(id)}`, "GET", undefined, signal);
      return { ...data, listings: data.listings.map(withImage) };
    },
    quoteMulti: (body: MultiCheckout, signal: AbortSignal) => request<StoreQuote[]>("/api/orders/multi/quote", "POST", body, signal),
    placeMulti: (body: MultiCheckout) => request<MerchantOrder[]>("/api/orders/multi", "POST", body),
    placeOrder: (body: PlaceOrderRequest) => request<MerchantOrder>("/api/orders", "POST", body),
    quoteGuestOrder: (body: Pick<PlaceOrderRequest, "merchantId" | "items" | "promoCode" | "scheduledFor" | "usePoints" | "deliveryLatitude" | "deliveryLongitude" | "collect" | "branchId" | "bestCode">, signal?: AbortSignal) => request<OrderQuote>("/api/orders/guest/quote", "POST", body, signal, false),
    placeGuestOrder: (body: { order: PlaceOrderRequest; contactName: string; contactPhone: string }) => request<{ order: MerchantOrder; accessToken: string }>("/api/orders/guest", "POST", body, undefined, false),
    guestOrder: (id: string, token: string, signal?: AbortSignal) => request<MerchantOrder>(`/api/orders/guest/${encodeURIComponent(id)}`, "GET", undefined, signal, false, { "X-Guest-Order-Token": token }),
    cancelGuestOrder: (id: string, token: string) => request<MerchantOrder>(`/api/orders/guest/${encodeURIComponent(id)}/cancel`, "POST", undefined, undefined, false, { "X-Guest-Order-Token": token }),
    myOrders: (page = 1, signal?: AbortSignal) => request<MerchantOrder[]>(`/api/orders/mine?page=${page}`, "GET", undefined, signal),
    cancelOrder: (id: string) => request<MerchantOrder>(`/api/orders/${encodeURIComponent(id)}/cancel`, "POST"),
    merchantOrders: (page = 1, signal?: AbortSignal) => request<MerchantOrder[]>(`/api/merchants/orders?page=${page}`, "GET", undefined, signal),
    updateMerchantOrder: (id: string, status: MerchantOrderStatus, details?: { preparationMinutes?: number; deliveryPin?: string }) => request<MerchantOrder>(`/api/merchants/orders/${encodeURIComponent(id)}/status`, "POST", { status, ...details }),
    logout: () => {
      authAttempt++;
      // End the renewable sign-in too; it works even after the access token has expired.
      if (renewable(session)) void sessionCall("logout", session.user.id).catch(() => {});
      setSession(null);
    },
    /** Renew the current access token now (used shortly before it expires). */
    renew,
    /**
     * Continue a renewable sign-in in a tab that has no valid access token:
     * `userId` renews that account (a refreshed tab); without it, the browser's most
     * recent sign-in is used (a new tab). Resolves to null when there is none.
     */
    resume: async (userId?: string) => {
      const attempt = ++authAttempt;
      const version = sessionVersion;
      try {
        const response = await sessionCall(userId ? "refresh" : "resume", userId);
        if (!response.ok) return null;
        const next = await response.json() as AuthResponse;
        if (attempt !== authAttempt || version !== sessionVersion || session || typeof next?.accessToken !== "string" || (userId && next.user?.id !== userId)) return null;
        setSession(next);
        return next.user;
      } catch { return null; }
    },
    subscribeSession: (listener: (session: AuthResponse | null) => void) => {
      listeners.add(listener);
      return () => { listeners.delete(listener); };
    },
    /** Current login (token + user), or null. Used by lib/auth.tsx to survive page refreshes. */
    getSession: () => session,
    /** Put back a saved login. Ignored if it has already expired. */
    restoreSession: (saved: unknown) => {
      authAttempt++;
      const value = saved as Partial<AuthResponse> | null;
      const valid = value && typeof value.accessToken === "string" && value.accessToken.length > 0
        && typeof value.expiresAt === "string" && Date.parse(value.expiresAt) > Date.now()
        && value.user && typeof value.user.id === "string" && typeof value.user.fullName === "string"
        && typeof value.user.phoneNumber === "string"
        && ["Customer", "Driver", "Admin", "Merchant"].includes(value.user.role);
      setSession(valid ? value as AuthResponse : null);
      return session !== null;
    },
    /** A readable, successful health response from this API, including CORS. */
    isOnline: async () => {
      try {
        const response = await fetch(`${baseUrl.replace(/\/$/, "")}/health`, { cache: "no-store", credentials: "omit", signal: AbortSignal.timeout(4000) });
        if (!response.ok) return false;
        const health = await response.json();
        return health?.status === "ok";
      }
      catch { return false; }
    },
    me: (signal?: AbortSignal) => request<User>("/api/auth/me", "GET", undefined, signal),
    refreshMe: async (signal?: AbortSignal) => {
      const token = session?.accessToken;
      const revision = profileRevision;
      const user = await request<User>("/api/auth/me", "GET", undefined, signal);
      if (revision === profileRevision && session && session.accessToken === token && session.user.id === user.id && JSON.stringify(session.user) !== JSON.stringify(user))
        setSession({ ...session, user });
      return user;
    },
    updateProfile: async (body: { fullName: string }) => {
      const token = session?.accessToken;
      profileRevision++;
      try {
        const user = await request<User>("/api/auth/me", "PATCH", body);
        // Preserve a photo saved while the name request was in flight.
        if (session && session.accessToken === token && session.user.id === user.id) setSession({ ...session, user: { ...session.user, fullName: user.fullName } });
        return user;
      } finally { profileRevision++; }
    },
    saveProfilePhoto: async (file: File | null) => {
      const token = session?.accessToken;
      const form = file ? new FormData() : undefined;
      if (file) form!.append("file", file);
      profileRevision++;
      try {
        const user = await request<User>("/api/auth/me/avatar", file ? "POST" : "DELETE", form);
        if (session && session.accessToken === token && session.user.id === user.id) setSession({ ...session, user: { ...session.user, avatarUrl: user.avatarUrl } });
        return user;
      } finally { profileRevision++; }
    },
    rides: (page = 1, signal?: AbortSignal) => request<Ride[]>(`/api/rides?page=${page}`, "GET", undefined, signal),
    myRides: (page = 1, signal?: AbortSignal) => request<Ride[]>(`/api/rides/mine?page=${page}`, "GET", undefined, signal),
    ride: (id: string, signal?: AbortSignal) => request<Ride>(`/api/rides/${encodeURIComponent(id)}`, "GET", undefined, signal),
    bookRide: (body: BookRideRequest) => request<Ride>("/api/rides", "POST", body),
    bookGuestRide: (ride: BookRideRequest, contact: GuestRideContact) => request<{ ride: Ride; accessToken: string }>("/api/rides/guest", "POST", { ride, ...contact }, undefined, false),
    guestRide: (id: string, token: string, signal?: AbortSignal) => request<Ride>(`/api/rides/guest/${encodeURIComponent(id)}`, "GET", undefined, signal, false, { "X-Guest-Ride-Token": token }),
    cancelGuestRide: (id: string, token: string) => request<Ride>(`/api/rides/guest/${encodeURIComponent(id)}/cancel`, "POST", undefined, undefined, false, { "X-Guest-Ride-Token": token }),
    updateRideStatus: (id: string, status: RideStatus, pin?: string, extra?: { reason?: string; acceptFee?: number }) =>
      request<Ride>(`/api/rides/${encodeURIComponent(id)}/status`, "PATCH", { status, ...(pin && {pin}), ...extra }),
    rideCancellation: (id: string, signal?: AbortSignal) => request<RideCancellationQuote>(`/api/rides/${encodeURIComponent(id)}/cancellation`, "GET", undefined, signal),
    rideAtPickup: (id: string) => request<Ride>(`/api/rides/${encodeURIComponent(id)}/at-pickup`, "POST"),
    rideSafety: (id: string, signal?: AbortSignal) => request<RideSafetyStatus>(`/api/rides/${encodeURIComponent(id)}/sos`, "GET", undefined, signal),
    raiseSos: (id: string, report: SosReport) => request<RideSafetyStatus>(`/api/rides/${encodeURIComponent(id)}/sos`, "POST", report),
    emergencyContact: (signal?: AbortSignal) => request<{ contact: EmergencyContact | null }>("/api/safety/contact", "GET", undefined, signal),
    saveEmergencyContact: (contact: { name: string; phone: string }) => request<{ contact: EmergencyContact | null }>("/api/safety/contact", "PUT", contact),
    adminSafety: (all: boolean, signal?: AbortSignal) => request<AdminSafetyAlert[]>(`/api/admin/safety${all ? "?all=true" : ""}`, "GET", undefined, signal),
    handleSafetyAlert: (id: string, action: "acknowledge" | "resolve", note?: string) =>
      request<SafetyAlertSummary>(`/api/admin/safety/${encodeURIComponent(id)}`, "POST", { action, ...(note && { note }) }),
    updateRideLocation: (id: string, location: RideLocation, signal?: AbortSignal) => request<Ride>(`/api/rides/${encodeURIComponent(id)}/location`, "PATCH", location, signal),
    stopRideLocation: (id: string, signal?: AbortSignal) => request<Ride>(`/api/rides/${encodeURIComponent(id)}/location`, "DELETE", undefined, signal),
    availableDrivers: () => request<Driver[]>("/api/drivers/available"),
    createDriver: (body: { userId: string; vehicleType: string; vehiclePlate: string }) => request<Driver>("/api/drivers", "POST", body),
    simulatePayment: (rideId: string) => request<Payment>("/api/payments", "POST", { rideId }),
    myPayments: (page = 1, signal?: AbortSignal) => request<Payment[]>(`/api/payments/mine?page=${page}`, "GET", undefined, signal),
    reviewRide: (rideId: string, rating: number, comment?: string) => request<Review>("/api/reviews", "POST", { rideId, rating, comment }),
    createTopUp: (amount: number, currency: Currency = "USD") => request<TopUp>("/api/wallet/topups", "POST", { amount, currency, method: "bakong_khqr" }),
    topUpStatus: (id: string, signal?: AbortSignal) => request<TopUp>(`/api/wallet/topups/${encodeURIComponent(id)}`, "GET", undefined, signal),
    cancelTopUp: (id: string) => request<TopUp>(`/api/wallet/topups/${encodeURIComponent(id)}/cancel`, "POST"),
    banners: async (signal?: AbortSignal) => (await request<Banner[]>("/api/banners", "GET", undefined, signal)).map(withImage),
    driverReviews: (id: string, page = 1) => request<Review[]>(`/api/drivers/${encodeURIComponent(id)}/reviews?page=${page}`),
  };
}
