# Grab Platform

University group project (Group 6). We research the Grab super-app and build a small working demo of it: a Next.js front end that talks to a back-end API.

Services: **GrabRide, GrabFood and GrabExpress** (Express replaces Mart).

## Live operations, timed offers and arrival estimates

Open **Admin → Live operations** to follow active rides, restaurant deliveries, parcels, available drivers and SOS reports. On **Driver**, select **Use my location** to receive timed offers. Customers can follow estimated arrivals in **Orders** and **Rides**. See the [Phase 16 demo](OPERATIONS.md#16-live-operations-and-dispatch). These changes use the existing database schema.

## Sessions, ride safety, SQL restaurants, Claude assistant and CI

Sign-ins now last across tabs and restarts (14 days without use, at most 30). Rides have cancellation fees, no-show reports and an **SOS** button with a safety queue under **Admin → Rides**. The six sample restaurants live in SQL, and **Food** lists every approved restaurant. The shopping assistant asks Claude when the API has credentials, and the on-device model answers otherwise. Playwright browser tests and GitHub Actions run everything against throwaway databases. See [the walkthrough](OPERATIONS.md#15-sessions-ride-safety-sql-restaurants-claude-assistant-and-browser-tests) and apply the `RefreshSessions` and `RideSafety` migrations first.

## More services

Open **Home → More services** or `/plus`. The [30-feature walkthrough](ADVANCED_FEATURES.md) covers the trip planner, pickup branches, kitchen stock, prepaid meal plans, QR handoffs, demo wallet transfers, parcel claims and analytics. Use a separate browser profile for each role.

## Shopping assistant, multi-store checkout and dispatch

Try [the five-feature demo](OPERATIONS.md#14-shopping-and-dispatch-demo). Compare prices in **Home → AI shopping assistant**, pay for up to four partner stores together and follow each delivery in **Orders**. On **Driver**, check live pickup demand, get a job suggestion or take two ready orders from the same restaurant. **Admin → Orders** shows the demand map above assigned deliveries.

## Group lunches, parcel routes and restocking

Open **Food → Group orders** to invite friends to an order and split the bill. Try the route suggestion on **Express → Send a parcel** and the seven-day forecast under **Merchant → Listings**. The [walkthrough](OPERATIONS.md#13-group-lunch-parcel-routes-and-restocking) includes a two-account demo.

## Advanced shopping and dispatch

[Try the five new features](OPERATIONS.md#12-advanced-shopping-and-dispatch) with a customer, merchant and driver account. The walkthrough covers live SignalR updates, nearby job suggestions, product add-ons, stock history and recommendations.

## Food delivery, parcel photos and scheduled rides

See the [demo steps](OPERATIONS.md#11-food-handoff-parcel-photos-and-scheduled-rides) for distance-based GrabFood fees, kitchen preparation times, automatic cancellation, delivery PINs, private GrabExpress photos and advance GrabRide bookings.

## Walkthrough

See the [feature and setup guide](OPERATIONS.md) for search, order filters, password recovery, reviews, store hours, distance-based fares, driver dispatch, tracking, wallet payments, invoices, approvals, support and analytics.

Phases 6–10 add booking retries, dispatch recovery, parcel cash collection and returns, product variants, galleries, scheduling, settlement reports, payout requests, booking chat, browser alerts and loyalty rewards. See [the operations guide](OPERATIONS.md#6-booking-retries-and-dispatch-problems) for the demonstration sequence and provider settings.

Apply `dotnet ef database update --project backend` through `AdvancedPlatform` on the API host. Run `npm ci` in `frontend` for the SignalR client, then restart the services. The `PlatformOperations` migration preserves existing merchants. An administrator must approve newly registered merchants before they can publish or accept work. Use the development demo wallet for the class walkthrough.

## Try the new features

On the API host, run `dotnet ef database update --project backend` from the repository root and restart the API. The `MerchantInventory` and `ParcelDeliveryPin` migrations preserve existing listings and orders. Frontend-only teammates can continue using the shared API once its host is updated.

Use two browser tabs, one signed in as a customer and the other as a GrabExpress merchant.

1. **Send a parcel.** In Express, select **Send a parcel**, choose the pickup and up to five drop-offs, enter the contacts and check the fare. Choose immediate or scheduled pickup. After booking, open **My deliveries** to see a separate six-digit PIN for each recipient. Give the appropriate PIN to each recipient to share at handoff. No SMS is sent.
2. **Deliver the parcel.** In the merchant dashboard, open **Parcel requests** and accept a job. Share location if desired, confirm pickup, start delivery and enter the recipient’s PIN at each stop. Location sharing requires browser permission and HTTPS or localhost. Keep this tab open. The courier can also record a failed stop with a reason. The customer can cancel before pickup.
3. **Track inventory.** In **Your listings**, set an available quantity on a published product. Leave it blank for unlimited stock. Orders reserve stock at checkout, including guest orders. Cancellation or rejection returns those units. Published products with five or fewer units appear in the merchant alert. Zero means sold out.
4. **Review sales.** Buy a listing through the store and complete the delivery. For food, mark it ready before pickup and use the customer’s PIN at handoff. In **Sales**, check today, the last 7 days or the last 30 days and export the report as CSV. Sales use Phnom Penh dates, exclude delivery fees and reflect discounts. Best sellers show gross product sales before discounts. GrabFood merchants have the same inventory and sales tools.

Parcels can travel by motorcycle, rickshaw or car. Fares use straight-line estimates and simulated cash at pickup. Product sales and parcel fees are separate.

**Running a team clone?** With Node.js 24 installed, run the following from your clone:

```powershell
cd frontend
npm ci
npm run dev:team
```

Open the local website address printed by Next.js. Team mode connects to the project’s central SQL-backed API and checks its database identity before starting. Keep the central host online. For other networks, an alternative host address, or running the central PC itself, see [shared setup](SHARED_SETUP.md).

- [Run the frontend](frontend/README.md)
- [Super-admin dashboard and setup](ADMIN_DASHBOARD.md)
- [Frontend audit and verification](frontend/AUDIT.md)
- [Security review, fixes and remaining limitations](SECURITY_AUDIT.md)
- [Run the ASP.NET Core / Entity Framework API](backend/README.md)
- [Original backend integration plan](backend/IMPLEMENTATION_PLAN.md)

## Research outline

The book and the slides follow these twelve sections:

1. Introduction
2. Background
3. Their business platform
4. Challenges and opportunities
5. Functionalities and features
6. Customer/user experience
7. UX/UI design
8. System design (logical and physical design)
9. Back-end API endpoints specification
10. Technologies
11. Summary
12. References
