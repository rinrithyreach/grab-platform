# Grab Platform API

Base URL: `http://localhost:5000` on the API host; the frontend normally accesses it through `/backend`. Development Swagger UI: `/swagger`; OpenAPI JSON: `/swagger/v1/swagger.json`. All bodies/responses are JSON with camelCase properties and string enums. UUID identifiers and UTC ISO 8601 timestamps are used. Protected endpoints require JWT Bearer. Registration/login, public merchant offers/storefronts/images, banners, public store reviews and sync status allow anonymous reads. In Swagger click **Authorize** and paste the access token without the `Bearer` prefix. Swagger's global security display also appears on anonymous routes.

## More services

See [the service walkthrough](../ADVANCED_FEATURES.md) and the request types in Development Swagger. All routes in the table use the `/api/plus` prefix. The client provides an Idempotency-Key for trips, meals and payments. The standard single-store quote and checkout bodies also accept `collect`, `branchId` and `bestCode`. Standard ride booking accepts `verifyPickup`. Drivers and ride merchants send `pin` on start and use `POST /api/rides/{id}/arrive` with the current stop name and coordinates before completing a multi-stop trip.

| Resource | Methods | Access |
|---|---|---|
| `estimate`, `trips`, `leave/{id}` | POST, plus GET on trips | Customer |
| `benefits`, `branches/{merchantId}` | GET | Customer |
| `pay`, `meals`, `events` | POST | Customer |
| `kitchen` | GET and POST | Approved restaurant |
| `share/{ride or parcel}/{id}` | POST, add `?revoke=true` to invalidate | Booking owner, using ride ID or parcel stop ID |
| `track`, `window` | POST | Anyone holding the active link key, provided in the body |
| `scan/{stopId}` | POST | Assigned courier |
| `claims` | GET | Sender or administrator with refunds.view |
| `claims/{stopId}` | POST multipart photo, reason and amount | Sender |
| `claims/{stopId}`, `claims/{stopId}/decision` | GET evidence, POST decision | Administrator with refunds.view or refunds.manage respectively |
| `insights` | GET | Administrator with analytics.view |

## Platform operations

Apply migrations through `AdvancedPlatform` before using these routes. See the [workflow guide](../OPERATIONS.md) for setup, permissions and payment modes. Swagger exposes the full request models.

| Route | Purpose |
| --- | --- |
| `GET /api/merchants/offers?search=rice` | Public search across published products, approved businesses and categories |
| `GET /api/order-history?page=1&status=Delivered&from=2026-12-01&to=2026-12-14` | Customer or merchant history with optional `search` and inclusive Phnom Penh dates. Returns `orders`, `page`, `pageSize`, `total` and `pending` |
| `POST /api/auth/password` and `POST /api/auth/recovery-code` | Provide the current password. Changing it also requires `newPassword` |
| `POST /api/auth/reset-password` | Send `phoneNumber`, `code` and `newPassword`. Super administrators can issue temporary codes via `POST /api/auth/assisted-reset` with a verified phone number and reason |
| `GET /api/feedback/{merchantId}` | Public rating summary and recent reviews. Optional `listingId` selects product reviews |
| `POST /api/feedback` | Customer rating from 1 to 5 with optional comment. Include `rideId` or `orderId`. Product feedback also requires `listingId` |
| `GET /api/driver-jobs` | Driver work, assigned contact details and gross totals. `GET /api/driver-jobs/vehicles` exposes available vehicle types publicly |
| `POST /api/driver-jobs/{id}/request` | Food merchant requests a driver for an accepted order. Drivers post to `claim`, `pickup` and `deliver` in sequence |
| `PATCH /api/driver-jobs/{id}/location` | Assigned driver shares a location during delivery. `DELETE` clears the point |
| `GET /api/wallet` | Customer balance, most recent transactions and pending top-ups |
| `POST /api/wallet/topups` | Create a QR using `amount` in USD and payment `currency` of USD or KHR. Poll `GET /api/wallet/topups/{id}` to verify payment. `POST /api/wallet/topups/{id}/simulate` is restricted to development demo mode |
| `POST /api/orders/{id}/refund` | Customer submits `reason` and optional receipt `lineId` for a delivered wallet order. Omit the line for a full refund. |
| `GET /api/support` and `POST /api/support` | Read own tickets or submit `subject` and `message` |
| `GET /api/admin/operations/{kind}?page=1` | Authorized `merchants`, `support` or `refunds` queue. Display 25 records and use a 26th entry to indicate a next page |
| `POST /api/admin/operations/{kind}/{id}` | Submit an `action` and `reason`. Use `Resolved` for tickets, `Approved` or `Rejected` for applications and refunds |
| `GET /api/admin/operations/analytics/daily?days=7` | Report for 7, 30 or 90 days |

## Fulfillment, settlement and customer rewards

The web client sends an `Idempotency-Key` UUID on POST requests to `/api/orders`, `/api/orders/guest`, `/api/rides`, `/api/rides/guest`, `/api/deliveries` and `/api/wallet/topups`. Reuse it for the same body on a retry. The API retains protected receipts for 24 hours. A mismatched body returns 409. Older clients that omit the header have no retry protection.

Listing writes can include `gallery` with up to five extra image IDs and `choices` with up to twelve variants. Each choice has `name`, `price` and `stock`. Include `id` and `originalStock` when updating a saved choice. Order and quote requests use `items[].choiceId` with its parent `listingId`. Optional `scheduledFor` takes a timestamp with offset for GrabFood. Optional `usePoints` applies a 100-point redemption. A ride cancelled by the 15-minute expiry job has `expired` set to true.

| Endpoint | Function |
| --- | --- |
| `POST /api/merchants/availability` | Set `pausedUntil` or clear with null. Express couriers can change `courierVehicle` |
| `POST /api/driver-jobs/{id}/issue` | Specify `reason` for pre-pickup release or a failed delivery. Store or administrator can verify the return with `returned` set to true |
| `GET /api/admin/dispatch` | Active assigned orders and delivery issues |
| `GET /api/deliveries/courier/outstanding` | Assigned failed stops and outstanding COD payouts |
| `POST /api/deliveries/{id}/stops/{stopId}/retry` or `return` | Retry with a new PIN or confirm return to sender |
| `GET /api/admin/feedback?page=1` or `POST /api/admin/feedback/{id}` | List merchant feedback or submit `Hide` or `Restore` with a reason |
| `GET /api/earnings` and `POST /api/earnings/request` | Own wallet allocations and full-balance payout request |
| `GET /api/admin/finance?days=30` | Finance summary, requests and pending verification |
| `POST /api/admin/finance/rate` and `POST /api/admin/finance/{id}` | Super administrator sets `rate` or records a payout decision with `paid` and `note` |
| `GET /api/chat` | Active signed-in bookings for the current participant |
| `GET /api/chat/{id}` and `POST /api/chat/{id}` | Latest 80 posts or send `text` up to 600 characters |
| `GET /api/push/key` and `POST /api/push` | Retrieve the VAPID public key or register `endpoint`, `key` and `auth`. Submit the endpoint alone to remove the subscription |
| `GET /api/rewards` and `POST /api/rewards/invite` | Own points and invitation code, or apply another customer's `code` before the first order |

## Administrator self-service profile

`GET /api/admin/profile` and `PATCH /api/admin/profile` operate on the authenticated administrator's own account and require no section-management permission. Updates accept `fullName`, nullable `email`, optional `contactPhone`, `jobTitle`, `bio`, `refreshSeconds` (0, 15, 30 or 60), `compactTables`, `version` and optional `currentPassword`. Phone-only administrators may keep `email: null`; existing sign-in emails cannot be removed. Adding or changing an email requires the current password and rotates the session. The response contains `{ profile, session }` so the client can refresh the displayed name and saved login. Biography text allows line breaks, up to 500 characters. Stale versions return 409. Successful edits and their activity-log records are saved together.

## Cross-device account data

All devices must use the same central API/database; see [shared setup](../SHARED_SETUP.md). `GET /api/sync/status` is public and returns `{ "status": "ok", "storageId": "<persistent database UUID>" }`. Compare this Storage ID and the configured API destination between PCs. A separately initialized database receives a different ID. This endpoint queries SQL; `/health` remains only a process-liveness check.

`GET /api/account-data` requires sign-in and returns `{ "version": 0, "data": {} }` for a new account. `PATCH /api/account-data` saves the full `{ version, data }` snapshot for the JWT subject and returns the incremented version. User IDs/roles in a request cannot target someone else's snapshot. All sections save in one SQL transaction; a stale/racing version returns 409. The `data` object permits only object-valued sections named `grab-shop-v1`, `grab-express-demo-v1`, `grab-wallet-v1`, `grab-profile-v1`, `grab-favorites-v1`, `grab-reviews-v1` and `grab-settings`. A serialized snapshot is limited to 1,000,000 characters, with a 2 MB HTTP request limit. Settings/review fields are additionally validated.

These sections persist the existing Food/Express/account demo state. Food/Express prices, payment simulations and delivery timelines still use the existing client logic; this is not a server-authoritative payment or fulfillment API. Live rides/merchant publishing retain their dedicated models and authorization.

`GET /api/store-reviews` is public. It projects only public review ID, store ID, display name, rating, comment and date from saved reviews; private order IDs, addresses, phone numbers and wallet data are omitted. When signed in, own reviews are excluded from this public projection because the frontend already reads them from its private snapshot.

The browser caches pending changes per account, polls every five seconds while visible, and refreshes on focus/reconnection. Independent section edits rebase against the latest server snapshot. Conflicting edits to one section pause saving until the user loads the server copy, with a device-local backup of pending state. Guest data is local and may be imported explicitly into empty account sections after sign-in. No API credentials or SQL/JWT secrets belong in frontend configuration.

## Endpoints

| Method | URL | Authorization / behavior | Success |
|---|---|---|---|
| POST | `/api/auth/register` | Anonymous; always creates Customer; phone normalized and unique | 201 AuthResponse |
| POST | `/api/auth/login` | Anonymous; generic invalid-credentials error | 200 AuthResponse |
| GET | `/api/auth/me` | Authenticated | 200 User |
| PATCH | `/api/auth/me` | Authenticated; update own display name only | 200 User |
| POST | `/api/auth/me/avatar` | Authenticated; multipart `file`, JPG/PNG/WebP up to 512 KB; replaces own profile photo | 200 User with `avatarUrl` |
| DELETE | `/api/auth/me/avatar` | Authenticated; remove own profile photo | 200 User with `avatarUrl: null` |
| GET | `/api/rides?page=1` | Customer: own; Driver: assigned plus Pending queue; Admin: all | 200 Ride[] |
| GET | `/api/rides/mine?page=1` | Customer: own; Driver: assigned; Admin: all administrative history | 200 Ride[] |
| GET | `/api/rides/{id}` | Owner, assigned driver, Admin; inaccessible records return 404 | 200 Ride |
| POST | `/api/rides` | Customer only; choose `vehicleType`: `Motorcycle`, `Rickshaw`, or `Classic`; fare generated on server | 201 Ride, Location header |
| PATCH | `/api/rides/{id}/status` | State machine below | 200 Ride |
| PATCH | `/api/rides/{id}/location` | Assigned GrabRide Merchant or Driver; Accepted/InProgress only | 200 Ride |
| DELETE | `/api/rides/{id}/location` | Assigned GrabRide Merchant or Driver; stop sharing on an active ride | 200 Ride |
| POST | `/api/rides/guest` | Public (no account). Body `{ ride: { …same as POST /api/rides }, contactName, contactPhone }`. Name 2–120 characters with letters; phone local Cambodian or international, normalized. Shares the booking rate limit (10/minute per IP) | 201 `{ ride, accessToken }` |
| GET | `/api/rides/guest/{id}` | Private: `X-Guest-Ride-Token` header from booking. Missing/incorrect token or account ride → 404 | 200 Ride |
| POST | `/api/rides/guest/{id}/cancel` | Same header; Pending or Accepted → Cancelled (frees the assigned merchant/driver), otherwise 409 | 200 Ride |

Guest rides (migration `GuestRides`): `Ride.customerId` is `null`; the guest name and normalized phone are stored on the ride and only the SHA-256 of the 256-bit access token is kept. Merchants see the guest name on open requests, and the rider phone (`customerPhone`) only on their accepted active ride — for both guests and account customers. Admin ride rows include `customerName`, `customerPhone` and `isGuest`, and can be searched by guest name or phone. The frontend keeps guest ride tokens in tab sessionStorage.

| POST | `/api/deliveries/quote` | Anonymous; server-priced parcel estimate, 60 requests/minute/IP | 200 DeliveryQuote |
| POST | `/api/deliveries` | Customer; server reprices and stores the delivery, 10 bookings/minute/IP | 201 ParcelDelivery, Location header |
| GET | `/api/deliveries/mine?page=1` | Customer's own deliveries, 50/page | 200 ParcelDelivery[] |
| GET | `/api/deliveries/{id}` | Customer owner, assigned GrabExpress courier, or Admin; otherwise 404 | 200 ParcelDelivery |
| PATCH | `/api/deliveries/{id}/cancel` | Customer owner; before pickup only | 200 ParcelDelivery |
| GET | `/api/deliveries/courier/inbox` | GrabExpress merchant; matching vehicle offers omit contact details | 200 DeliveryCourierInbox |
| POST | `/api/deliveries/{id}/accept` | GrabExpress merchant; one active job, rowversion-protected claim | 200 ParcelDelivery |
| PATCH | `/api/deliveries/{id}/status` | Assigned courier; Accepted → PickedUp → InTransit | 200 ParcelDelivery |
| PATCH | `/api/deliveries/{id}/stops/{stopId}/status` | Assigned courier; ordered Delivered/Failed stops; final stop completes delivery | 200 ParcelDelivery |
| POST | `/api/deliveries/{id}/stops/{stopId}/cod/collected` | Assigned courier; confirm COD collection before delivery | 200 ParcelDelivery |
| POST | `/api/deliveries/{id}/stops/{stopId}/cod/paid-out` | Assigned courier; confirm sender payout after delivery | 200 ParcelDelivery |
| PATCH/DELETE | `/api/deliveries/{id}/location` | Assigned courier during active job; share/stop sharing GPS | 200 ParcelDelivery |
| GET | `/api/drivers/available` | Signed-in accounts can see up to 100 available drivers. Only administrators with `drivers.view` receive license plates and precise coordinates. Other viewers receive null for those fields. | 200 Driver[] |
| POST | `/api/drivers` | Admin only; dedicated Customer account with no ride history; sets Driver role | 201 Driver |
| POST | `/api/payments` | Customer owner; completed ride; one payment per ride | 201 Payment |
| GET | `/api/payments/mine?page=1` | Customer's own records only | 200 Payment[] |
| POST | `/api/reviews` | Customer owner; completed ride with driver; one review per ride | 201 Review |
| GET | `/api/drivers/{id}/reviews?page=1` | Authenticated; driver must exist | 200 Review[] |
| GET | `/health` | Anonymous; process liveness only, does not probe SQL | 200 `{ "status": "ok" }` |

Paged lists return at most 50 records per page, with an empty array at the end; page must be 1–100000. No total-count wrapper. Driver pending queue necessarily contains pickup/destination details for acceptance; other customers cannot see them.

## Parcel delivery API

`POST /api/deliveries/quote` and `POST /api/deliveries` accept the same route and parcel fields. Booking additionally requires pickup/recipient names and valid phone numbers, descriptions, and `prohibitedItemsAcknowledged: true`. The quote is an estimate valid for five minutes; booking always recalculates on the server. Client-supplied `status`, `distanceKm`, or fare fields are ignored. Example:

```json
{
  "pickupAddress": "University of Phnom Penh", "pickupLatitude": 11.56, "pickupLongitude": 104.92,
  "pickupName": "Sender Sokha", "pickupPhone": "012345678",
  "serviceType": "Instant", "vehicleType": "Motorcycle", "paymentMethod": "CashAtPickup",
  "insuranceTier": "Basic", "prohibitedItemsAcknowledged": true,
  "stops": [{ "address": "Central Market, Phnom Penh", "latitude": 11.57, "longitude": 104.93,
    "recipientName": "Recipient Dara", "recipientPhone": "012345679", "description": "Books",
    "parcelSize": "Small", "weightKg": 2, "codAmount": 0 }]
}
```

Stops stay in the supplied order (one to five). Sizes are `Documents` (up to 0.5 kg), `Small` (3 kg), `Medium` (10 kg), and `Large` (50 kg). Motorcycle accepts up to 10 kg and Medium size, Rickshaw up to 30 kg, and Car up to 50 kg. `SameDay` is motorcycle-only. `Scheduled` requires `scheduledPickupAt` 30 minutes to seven days ahead; display/input times in Cambodia time (UTC+7). Each recipient's COD amount is at most $200. Insurance tiers `Basic`, `Standard`, `Premium` add $0, $0.20, $0.35; coverage limits are demo values to be surfaced in Phase 2.

The current demo tariff uses straight-line distance, not a road quote: Instant $1.50 + $0.45/km, SameDay $1.00 + $0.30/km, Scheduled $1.50 + $0.40/km, plus parcel size, vehicle, $0.50 per extra stop, insurance, and $0.25 per COD stop. The response breaks out each component in USD with `pricingMode: "DemoStraightLineUsd"`. Payment choices are recorded, but no real money moves. Wallet debit/refund and road-route pricing are not yet connected. The Express shop links to `/express/send`. New bookings appear in `/deliveries`, separate from previous demo records.

New bookings from the website set `requireDeliveryPin` to true. The API generates a separate six-digit PIN for each stop. Only the customer who created the booking receives the PIN in a stop’s `deliveryPin` field. The courier sees `requiresPin` and submits `{ "status": "Delivered", "deliveryPin": "123456" }` to the stop status endpoint at handoff. A wrong PIN returns 409. The endpoint allows eight updates per minute per stop. Completion, failure or cancellation clears the corresponding PIN. Older clients and existing deliveries without PINs remain supported.

Only the owner, assigned courier, or Admin can read the full delivery. Pending courier offers exclude sender/recipient phones and parcel descriptions. GrabExpress merchants can claim jobs matching the vehicle in their availability settings. The default is Motorcycle. Claims are protected by rowversion and a filtered unique active-courier index. Customer cancellation is free before pickup and releases the courier's slot. After pickup, the courier updates stops in order; COD collection must be confirmed before a COD stop can be delivered. Courier GPS is visible in authorized delivery details only while the job is active. Senders can issue a 48-hour tracking link per stop. The public response excludes private proof photos, cash, contacts and PINs.

## Requests

Register (phone number ≤30 input characters, password 12–128 characters; no name/email required):
```json
{ "phoneNumber": "012345678", "password": "use-your-own-long-password" }
```
Phone inputs default to Cambodia: local numbers with or without the leading 0 are stored as `+855…`; explicit international numbers use `+countrycode`. Spaces, dots, hyphens and parentheses are ignored. Equivalent formats identify the same account. This is password authentication; it does not send SMS or verify phone ownership. New accounts receive the display name `Customer`; existing account names/passwords are preserved.

Login:
```json
{ "phoneNumber": "012345678", "password": "use-your-own-long-password" }
```
Update your profile name (authenticated; trimmed name 2–120 characters, without control characters):
```json
{ "fullName": "Sokha Dara" }
```
`PATCH /api/auth/me` takes the account ID from the signed-in token. It updates only FullName, preserves the phone/password/role, and returns the updated User. Profile settings use this response to update the displayed account and saved browser session immediately. The navigation greeting shows the saved profile name, falling back to the phone number when no personal name is set.

Book (location labels 2–300 chars; latitudes -90…90, longitudes -180…180):
```json
{ "pickupLocation": "University", "destination": "Central Market", "pickupLatitude": 11.56, "pickupLongitude": 104.92, "destinationLatitude": 11.57, "destinationLongitude": 104.93, "vehicleType": "Rickshaw" }
```
Both account and guest bookings accept an optional ISO 8601 `scheduledFor` pickup time with an offset, 30 minutes to seven days ahead. Pending offers enter driver and merchant queues 15 minutes before pickup. The API blocks early starts and expires unanswered offers 15 minutes after pickup.

Omitting `vehicleType` defaults to `Motorcycle` for older clients. GrabRide merchants see and can accept pending rides for their registered vehicle type only.
Status:
```json
{ "status": "Accepted" }
```
Live GPS (`PATCH /api/rides/{id}/location`; required latitude/longitude, optional nonnegative accuracy in metres):
```json
{ "latitude": 11.552, "longitude": 104.918, "accuracy": 8 }
```
The server timestamps each GPS update and returns `driverLocation: { latitude, longitude, accuracy, updatedAt }` in the existing authorized ride/detail/inbox responses. Pending, completed, cancelled and unshared rides return `driverLocation: null`. Only the assigned driver or GrabRide merchant can write or clear it; other assignments return 404 and inactive rides return 409. Cancellation and completion clear the stored coordinates. Ride rowversion checks also protect GPS updates from racing lifecycle changes. The customer polls every two seconds and labels positions older than 30 seconds as paused. These ride-specific positions are not added to public merchant-area or available-driver feeds.

Driver onboarding (user must log in again after promotion):
```json
{ "userId": "00000000-0000-0000-0000-000000000001", "vehicleType": "Car", "vehiclePlate": "DEMO-001" }
```
Payment (amount and method are server-controlled; no card data accepted):
```json
{ "rideId": "00000000-0000-0000-0000-000000000002" }
```
Review (rating 1–5, optional comment ≤1000 chars):
```json
{ "rideId": "00000000-0000-0000-0000-000000000002", "rating": 5, "comment": "Good ride" }
```

Example UUIDs are placeholders; use actual response IDs.

## Response structures

AuthResponse:
```json
{ "accessToken": "<JWT>", "expiresAt": "2026-11-13T04:00:00Z", "user": { "id": "<uuid>", "fullName": "Customer", "phoneNumber": "+85512345678", "role": "Customer" } }
```
`GET /auth/me` returns the nested User object. Password hashes are never serialized.

Ride:
```json
{ "id": "<uuid>", "customerId": "<uuid>", "driverId": null, "pickupLocation": "University", "destination": "Central Market", "pickupLatitude": 11.56, "pickupLongitude": 104.92, "destinationLatitude": 11.57, "destinationLongitude": 104.93, "fare": 1.29, "pricingMode": "VehicleDistanceUSD", "vehicleType": "Motorcycle", "status": "Pending", "createdAt": "2026-11-13T03:00:00Z", "completedAt": null }
```
Driver:
```json
{ "id": "<uuid>", "fullName": "Demo Driver", "vehicleType": "Car", "vehiclePlate": "DEMO-001", "isAvailable": true, "currentLatitude": null, "currentLongitude": null }
```
Payment:
```json
{ "id": "<uuid>", "rideId": "<uuid>", "amount": 5.00, "paymentMethod": "Simulated", "status": "SimulatedSucceeded", "createdAt": "2026-11-13T03:15:00Z" }
```
Review:
```json
{ "id": "<uuid>", "rideId": "<uuid>", "driverId": "<uuid>", "rating": 5, "comment": "Good ride" }
```

## Ride transitions

| From → To | Who |
|---|---|
| Pending → Accepted | Available Driver; assigned atomically by server |
| Accepted → InProgress | Assigned Driver |
| InProgress → Completed | Assigned Driver; sets completedAt and releases availability |
| Pending → Cancelled | Customer owner or Admin |
| Accepted → Cancelled | Customer owner, assigned Driver, or Admin; releases driver |
| InProgress → Cancelled | Admin; releases driver |

Completed/Cancelled are terminal. Customers cannot assign drivers or choose fares. Admins cannot impersonate drivers to accept/start/complete. A driver cannot hold two active rides. Driver and ride rowversion checks cause a competing update to fail atomically rather than overwrite the winner.

## Errors

- 400: malformed JSON, invalid phone/coordinates/rating, missing/oversize fields, unsupported enum, invalid page.
- 401: missing, expired, tampered JWT; wrong credentials; account removed/role changed (sign in again).
- 403: role denied; unassigned driver tries to update ride.
- 404: missing or inaccessible private record.
- 409: duplicate phone/plate/payment/review, stale concurrent update, invalid lifecycle transition, account ineligible for driver onboarding.
- 429: auth endpoint rate limit (30 requests/minute per connecting IP).
- 500: sanitized unexpected server failure; consult server log using traceId.

Validation uses ASP.NET ValidationProblemDetails with `errors: { field: [messages] }`. Service failures return ProblemDetails with `status`, `title`, `detail`, and `traceId`. Framework 401/403/429 responses may have empty bodies; the frontend handles these too. Example:
```json
{ "status": 409, "title": "Request rejected", "detail": "Ride already paid.", "traceId": "<trace>" }
```

JWTs are short lived (30 minutes by default), issuer/audience/signature/lifetime/algorithm validated. Database role checks invalidate stale role tokens. Logout removes the browser's in-memory token; there is no server revocation list or refresh-token endpoint. Use HTTPS outside local development. CORS permits only configured origins; no cookie credentials are used.

## Merchant profiles and publishing

The merchant service is fixed at registration. `PATCH /api/merchants/me` must include the registered `service`; attempting to change it returns 400 without changing the profile. Accounts manage only their registered service.

Merchants register for one service: `GrabRide`, `GrabFood` or `GrabExpress`. Each merchant account has the `Merchant` role and one business profile. A sign-in phone must be unique across all account types. Customer registration still assigns Customer; the dedicated merchant endpoint assigns only Merchant, never Driver/Admin.

**GrabRide** registration needs the rider's name, phone number, password, vehicle type, license plate and location. Send `phoneNumber` and `password` at the top level, and `profile: { "service": "GrabRide", "ownerName": "Dara Sok", "vehicleType": "Rickshaw", "motorcycleLicensePlate": "1AB-1234", "address": "Phnom Penh" }`. Choose `Motorcycle`, `Rickshaw` or `Classic`; omitted `vehicleType` defaults to `Motorcycle` for older clients. Other profile fields may be omitted. The server uses the name as the public display name and the sign-in phone as the public contact phone at registration. The private dashboard returns `motorcycleLicensePlate`; public profile/offer/banner DTOs omit it. Plate values are trimmed, converted to uppercase and must contain 2–30 characters without control characters. Ride location accepts 2–300 characters. For GrabRide profile PATCH, provide `service`, `ownerName`, `contactPhone`, `address`, `vehicleType` and `motorcycleLicensePlate`; the store fields remain unnecessary.

The frontend's location picker fills this same `address` field with either `Sangkat name, Khan District name, Phnom Penh` or `GPS: latitude, longitude` (six decimal places). District and sangkat choices use the bundled NCDD reference; selecting Use current location immediately requests device coordinates from the browser, with a retry button only after failure. There are no new API fields, external reverse-geocoding calls or database migrations for these two location modes. Existing saved textual locations remain readable.

GrabRide registration and profile PATCH also accept `openingHours` for the weekly work schedule, for example `"Mon 08:00-17:00; Fri 09:00-18:00; Sun 18:00-02:00"`. Days are `Mon`, `Tue`, `Wed`, `Thu`, `Fri`, `Sat`, `Sun`; each may appear once, with distinct valid `HH:mm` start/end times. The API normalizes entries into Monday–Sunday order. Omitted days are off, and an empty or omitted schedule means no working days. Times use Cambodia time (UTC+7); an earlier end time means the next day. Invalid or duplicate shifts return 400. Hours use the existing database column. GrabRide accounts manage schedules instead of listings: image uploads and listing writes return 400, `GET /api/merchants/me` returns `listings: []`, and public offers/banners exclude GrabRide listings. GrabRide storefront requests return 404. GrabFood/GrabExpress listing behavior is unchanged.

| Method and route | Access | Result |
|---|---|---|
| `POST /api/merchants/register` | Public, auth rate limit | 201 AuthResponse, hashed password and a pending SQL-backed profile |
| `POST /api/merchants/login` | Public, auth rate limit | AuthResponse; phone/password body; non-merchant account returns 403 |
| `GET /api/merchants/sales?days=7` | GrabFood or GrabExpress merchant | Own delivered product sales for 1, 7 or 30 calendar days |
| `GET /api/merchants/me` | Merchant | `{ profile, listings }`, including own drafts |
| `PATCH /api/merchants/me` | Merchant | Save the full business profile; other accounts cannot target a profile ID |
| `GET /api/merchants/ride-requests` | GrabRide Merchant | `{ requests: [{ ride, customerName }], activeRide: { ride, customerName } \| null }`. Returns at most 25 pending, unclaimed requests that this merchant has not declined; an assigned active ride takes priority. Other merchant services return 403. |
| `POST /api/merchants/ride-requests/{id}/response` | GrabRide Merchant | Required body `{ "accept": true }` or `{ "accept": false }`; returns the updated inbox. Accept assigns the merchant and changes the ride to Accepted. Decline persists only for that merchant and keeps the customer ride Pending. Unavailable requests or a second active assignment return 409. Repeating the same recorded response is idempotent. |
| `POST /api/merchants/images` | Merchant | Multipart form field `file`; returns `{ id, imageUrl }` |
| `POST /api/merchants/listings` | Merchant | 201 listing; requires an image owned by this merchant |
| `PATCH /api/merchants/listings/{id}` | Owning merchant | Updated listing; another merchant's ID returns 404 |
| `GET /api/merchants/offers?service=GrabFood&page=1` | Public | Published offers, 24 per page; optional service filter |
| `GET /api/merchants/ride-areas?page=1` | Public | Registered GrabRide merchant map fields: `id`, public display `name`, saved `address`, `openingHours`, `vehicleType`; 100 per page, including accounts without listings. Other services and accounts no longer in the Merchant role are excluded. No account user ID, phone, email, password or license plate is returned. These are registration locations, not live positions or availability. |
| `GET /api/merchants/{id}` | Public | `{ merchant, listings }`; 404 if there are no published listings |
| `GET /api/banners` | Public | Active admin-uploaded homepage banners (by `sortOrder`), then the latest 12 updated published listings with `showInSlideshow: true` |
| `GET /api/banner-images/{id}/{version}` | Public | Admin banner image; cached as immutable because `version` changes when the image is replaced |
| `GET /api/admin/banners` | Admin `listings.view` | All admin banners, including hidden ones |
| `POST /api/admin/banners` | Admin `listings.manage` | Multipart: `image` (JPG/PNG/WebP, max 2 MB, required), `title` (≤80), `subtitle` (≤160), `linkUrl` (empty, `/path` or http(s) URL), `sortOrder` (0–999), `isActive`, `reason` (3–300). Max 20 banners |
| `PATCH /api/admin/banners/{id}` | Admin `listings.manage` | Same multipart fields; `image` optional (keeps the current picture) |
| `DELETE /api/admin/banners/{id}?reason=` | Admin `listings.manage` | Permanently deletes the banner; reason 3–300 characters |
| `GET /api/merchant-images/{id}` | Public | Stored image bytes with detected MIME type and `nosniff` |

GrabFood/GrabExpress merchant registration body (replace placeholders locally):

```json
{
  "phoneNumber": "<unique merchant sign-in phone>",
  "password": "<12–128 character password>",
  "profile": {
    "service": "GrabFood",
    "businessName": "Dara Kitchen",
    "ownerName": "Dara Sok",
    "contactPhone": "012345678",
    "email": null,
    "address": "Tonle Basak, Khan Chamkar Mon, Phnom Penh",
    "city": "Phnom Penh",
    "description": "Fresh Khmer meals cooked daily.",
    "openingHours": "Mon 08:00-20:00; Sat 08:00-20:00"
  }
}
```

Profile PATCH uses the same fields inside `profile` as its top-level body. Business/owner names: 2–120 characters; address: 5–300; city: 2–100; description: 10–1500; opening hours: empty or 3-200 characters for GrabFood and GrabExpress. Category/specialty is required only for GrabExpress; new GrabFood stores default to `Food`, and omitting it on an existing GrabFood profile preserves the saved category. GrabFood and GrabExpress frontends store selected weekly shifts in the existing `openingHours` field; previously saved text hours remain accepted. GrabFood and GrabExpress frontends store the chosen or detected location in `address`. Contact phone is normalized. Email is optional and validated when present. Invalid/whitespace-only required data is rejected.

Upload JPG, PNG or WebP files up to 2 MB. MIME types are inferred from file signatures; SVG and arbitrary files are rejected. Image URLs are API-relative, and the frontend resolves them against `NEXT_PUBLIC_API_URL`. Uploaded photos are publicly accessible even while a listing is a draft. There are at most 200 images and 100 listings per merchant.

Create/update listing body:

```json
{
  "title": "Khmer lunch set",
  "description": "Rice, grilled chicken and fresh vegetables.",
  "price": 4.50,
  "imageId": "<id returned by photo upload>",
  "isPublished": true,
  "showInSlideshow": true
}
```

Prices are USD, 0.01–999999.99 with at most two decimal places. Clear `isPublished` to hide a listing from public feeds, storefronts and banners while retaining it in the dashboard. Clear `showInSlideshow` to keep a published listing on service pages without featuring it in the homepage slideshow. Banner links point to `/partners/{merchantId}`. Public profiles omit owner name, user ID, sign-in phone and password/hash; they include only the explicit public business contact details. These offers support direct merchant enquiries, separate from the existing demo food checkout and ride/Express booking flows.

### Inventory and sales

A listing's `stock` is an optional integer. Blank or null means unlimited. A published listing at zero remains visible but cannot be ordered. For an edit, send the value read from the listing as `originalStock` and the desired available quantity as `stock`. For example, `"originalStock": 4, "stock": 12` restocks a listing that still has four units available. Send a null stock with the original quantity to disable tracking after all reservations close. Omitting both fields leaves existing inventory unchanged.

Quotes check available quantities. Checkout reserves tracked units in the same database transaction as the order. Customer or guest cancellation and merchant or admin rejection restore reserved units once. Concurrent stock changes can return HTTP 409. Refresh the listing or cart before retrying.

The sales endpoint returns `days` (date, orders, netSales), `products` (listingId, title, units, grossSales), and `discounts` in USD. Dates use delivery time in Phnom Penh, including today. Net sales exclude delivery fees and subtract discounts. Product totals use order-time prices before discounts. Only delivered shop orders count.

### Restock forecast

`GET /api/merchants/inventory` includes a `forecast` array. Each row contains `id` (listing), nullable `choice`, `title`, nullable `variant`, `stock`, `sold`, `nextWeek`, nullable `daysLeft` and `restock`. The window covers 30 days of completed sales excluding approved refunds. The suggested quantity is seven days of demand rounded up plus the low-stock threshold minus current stock, floored at zero.

## Group orders

These customer-only endpoints use the `FoodGroups` migration. All writes return the group ID. Refresh the view after each change, including an HTTP 409 conflict. SignalR sends a generic change event to participants.

| Method | Path | Behavior |
| --- | --- | --- |
| GET | `/api/food-groups` | Up to 50 recent active and placed groups belonging to the customer |
| POST | `/api/food-groups` | Send `merchantId`, `name`, `address` and, for distance pricing, `latitude` and `longitude` |
| GET | `/api/food-groups/{id}` | Invitation preview or member view with cart, payment shares and tracking |
| POST | `/api/food-groups/{id}` | Send an `action` and current `revision` |

Use `join` with a display `name`. Use `items` with the caller's entire `items` array in the ordinary checkout format and the caller's `cartVersion`. Edits from different participants can proceed together. Members can `leave` while open. The host can `remove` a participant by `memberId`, `lock` to request payment approvals, or `cancel` before placement. Any member can `reopen` to revoke all approvals or `approve` their own locked share. Final approval rechecks availability, line prices, fees, discounts and wallet balances before committing the order. Use the existing host order endpoints for post-placement actions.

## Merchant product orders

Customers order published GrabFood/GrabExpress listings from one merchant per order. The server re-reads every listing at checkout: the browser sends only listing IDs and quantities, never prices. Title and unit price are copied onto each order line, so later listing edits do not change past orders. `Cash` and `Card` are simulated. Signed-in customers can also pay in USD with `Wallet`. The default delivery fee is $1.50. GrabFood stores with a pickup point use the distance tariff described below.

| Method and route | Access | Result |
|---|---|---|
| `POST /api/orders` | Customer | 201 Order. Body `{ merchantId, items: [{ listingId, quantity }], deliveryAddress, note, paymentMethod }`. 1–30 lines, quantity 1–50 (duplicate lines are merged). Address needs 5–300 characters with letters and numbers. Unknown merchant → 404. A listing that is unpublished, unknown or from another merchant → 409 (reload the storefront). Merchants cannot order from their own store. |
| `GET /api/orders/mine?page=1` | Customer | Own orders, newest first, 20 per page |
| `POST /api/orders/{id}/cancel` | Customer owner | Pending → Cancelled. After the store responds → 409. Another customer's order → 404. |
| `POST /api/orders/guest/quote` | Public, GrabExpress only | Same quote body and pricing as `/api/orders/quote`. GrabFood → 403. First-order-only promotions are unavailable without an account. |
| `POST /api/orders/guest` | Public, GrabExpress only | Body `{ order: { merchantId, items, deliveryAddress, note, paymentMethod, promoCode?, expectedTotal? }, contactName, contactPhone }`; returns 201 `{ order, accessToken }`. Name must contain letters, 2–120 characters; phone accepts local Cambodian or explicit international format and is normalized. Same address, item, service availability and expected-total validation as account checkout. |
| `GET /api/orders/guest/{id}` | Private receipt token | Supply `X-Guest-Order-Token` header. Returns this guest order including contact details; missing/incorrect token or account order → 404. |
| `POST /api/orders/guest/{id}/cancel` | Private receipt token | Same header; Pending → Cancelled, otherwise 409. |
| `GET /api/merchants/orders?page=1` | Merchant | This store's orders: Pending first, then active, then finished; 20 per page. Includes `customerName` and `customerPhone` for delivery. |
| `POST /api/merchants/orders/{id}/status` | Owning merchant | Body `{ "status": "Accepted", "preparationMinutes": 20 }`. Food preparation takes 5–120 minutes. For self-delivery move to OnTheWay after pickup readiness and send `deliveryPin` when marking Delivered. The store can reject unassigned orders before delivery. |
| `POST /api/merchants/orders/{id}/ready` | Owning restaurant | Mark an accepted order ready, including when a driver is assigned. |
| `POST /api/driver-jobs/{id}/deliver` | Assigned driver | Send `{ "deliveryPin": "012345" }` for orders with `requiresPin`. A missing or incorrect PIN returns 409. |

Order response: `{ id, merchantId, merchantName, service, status, paymentMethod, items: [{ listingId, title, unitPrice, quantity, lineTotal }], subtotal, deliveryFee, total, deliveryAddress, note, createdAt, updatedAt, customerName, customerPhone }`. `customerName`/`customerPhone` are `null` in customer responses. Status changes use a rowversion, so simultaneous updates return 409 instead of overwriting each other.

Apply `GuestExpressOrders` for nullable customer links and guest contact snapshots. Guest receipt tokens have 256 bits of randomness; only their SHA-256 hashes are stored by the API. Tokens are returned only at creation and never in order lists or URLs. Guest booking/cancellation shares the IP booking limit (10/minute), and quote/receipt requests share the quote limit (60/minute). The frontend keeps receipt credentials in tab sessionStorage and polls status every five seconds. Guest orders appear in merchant inboxes and admin Express order details; neither endpoint exposes the token hash.
# Product promotions and coupons

Apply the `ProductPromotions` migration before starting the updated API.

| Method | Endpoint | Access / behavior |
| --- | --- | --- |
| GET | `/api/promotions` | Public promotion rules for product badges and demo pricing; no-store response |
| GET | `/api/admin/promotions` | `promotions.view`; all offers, including paused and scheduled |
| GET | `/api/admin/promotions/targets` | `promotions.view`; merchant store/product identifiers, including draft listings |
| POST | `/api/admin/promotions` | `promotions.manage`; create, returns `{ id }` |
| PUT | `/api/admin/promotions/{id}` | `promotions.manage`; update or pause |
| DELETE | `/api/admin/promotions/{id}?reason=...` | `promotions.manage`; remove future eligibility while preserving order history |
| POST | `/api/orders/quote` | Customer; `{ merchantId, items: [{ listingId, quantity }], promoCode? }`; returns validated subtotal, discount, codeDiscount, deliveryFee, total, promoCode and promotionNames |

Promotion writes accept `name`, nullable `code` (automatic when empty), `kind` (`percent`, `amount`, `freeDelivery`, `buyGetFree`), `value`, `minSubtotal`, nullable `maxDiscount`, `buyQuantity`, `freeQuantity`, nullable `storeId`/`productId`, `firstOrderOnly`, `isActive`, nullable ISO `startsAt`/`endsAt`, and an audit `reason`. Percentages are 0–100 (positive for percent discounts); money has at most two decimal places. Product targeting requires its store. Code matching is case-insensitive and codes are unique even while paused. End times are exclusive.

**Payment currency.** `POST /api/orders` and the guest `order` body accept optional `currency`: `"USD"` (default) or `"KHR"`; anything else → 400. Prices, totals and discounts stay in USD. Order responses add `currency`, `exchangeRate` (riel per dollar saved with the order, currently a fixed 4100) and `totalKhr` (the total in riel, rounded to the nearest 100 ៛) so riders know what to collect in cash. Older orders read as USD.

`POST /api/orders` also accepts optional `promoCode` and `expectedTotal`. Prices and promotions are recalculated from SQL; an outdated expected total returns 409. Merchant order responses include saved `discount`, `codeDiscount` and `promoCode`. Best automatic product discount plus automatic free delivery may stack with one coupon. Coupons reduce the eligible amount remaining after the automatic discount. First-order checks exclude cancelled/rejected merchant orders. These endpoints do not implement usage quotas.

## Product categories and subcategories

Apply the `ProductCategories` migration. Categories belong to `GrabFood` or `GrabExpress` and may have one level of children. Existing products remain uncategorized until assigned.

| Method | Endpoint | Access / behavior |
| --- | --- | --- |
| GET | `/api/categories?service=GrabFood` | Public; service is optional; returns ordered category definitions |
| GET | `/api/admin/categories?service=GrabExpress` | `categories.view`; also returns direct product and subcategory counts |
| POST | `/api/admin/categories` | `categories.manage`; create, returns `{ id }` |
| PUT | `/api/admin/categories/{id}` | `categories.manage`; update name, translation, parent, service or position |
| DELETE | `/api/admin/categories/{id}?reason=...` | `categories.manage`; delete an empty category |

Writes accept `service`, `name` (2–100 characters), optional `khmerName`, nullable `parentId`, `sortOrder` (0–999), and audit `reason` (3–300 characters). Duplicate names under the same service/parent return 409. Parent and child must belong to the same service; self-parenting, cycles, and a third level are rejected. Deleting a category with products or children, or changing its service while it has either, returns 409. Foreign keys protect category and listing relationships.

Merchant product create/update and admin listing updates accept nullable `categoryId`. Merchant dashboard listings, public offers/storefronts and admin listing rows include that identifier. Assignment to another service is rejected. `/api/merchants/offers` accepts optional `categoryId`; filtering occurs before its 24-product pagination and includes descendants when selecting a parent. Without a category filter, uncategorized products remain visible.

## Delivery pricing and private proof photos

Set a restaurant point with `pickupLatitude` and `pickupLongitude` on `POST /api/merchants/availability`. The storefront returns the effective coordinates. A GPS-formatted profile address supplies the default point. A merchant can send `clearPickup: true` to remove an override.

For a configured restaurant, include numeric `deliveryLatitude` and `deliveryLongitude` in both `POST /api/orders/quote` and `POST /api/orders`. The server computes $1 plus $0.30/km from straight-line distance rounded to three decimals, rounds the fee to cents and applies free-delivery promotions. Quotes include `distanceKm` and `etaMinutes`. Send the quote's `total` as `expectedTotal`. Order history includes `estimatedReadyAt`, `readyAt`, `estimatedDeliveryAt`, `expired` and `requiresPin`. Only the buyer receives the food PIN.

Use multipart form data for these optional courier actions. Each saves the image and updates the handoff together. Existing JSON operations remain available for handoffs without photos.

| Endpoint | Request or result |
| --- | --- |
| `POST /api/deliveries/{id}/pickup-proof` | Send `file` to confirm pickup with a photo. |
| `POST /api/deliveries/{id}/stops/{stopId}/proof` | Send `file` and, when required, `deliveryPin`. Cash collection and stop order rules still apply. |
| `GET /api/deliveries/{id}/proof/{photoId}` | The sender and assigned courier can request `pickupProofPhotoId` or a stop's `proofPhotoId`. The JSON response contains an inline image in `url`. |

JPG, PNG and WebP files up to 2 MB are supported. Proof photos are excluded from the public image endpoint and listing editor.
