# Grab platform walkthrough

Use [shared setup](SHARED_SETUP.md) to run the API and frontend. On the API host, run `dotnet ef database update --project backend` from the repository root, then restart the API and frontend. Apply migrations through `AdvancedPlatform`. See [More services](ADVANCED_FEATURES.md) for the latest workflows. The first migration keeps existing merchants approved. New registrations enter the approval queue.

For a demonstration, use separate browser profiles for the customer, merchant, driver and administrator. Start with merchant approval in step 5 and use the development payment mode in step 4.

## 1. Find products and manage an account

- Search from the home page for a product, business or category. Results include published partner listings, translated sample names and sample restaurants. A partner item links directly to its detail page.
- Open **Orders** as a customer or the merchant order list. Search by part of an order ID, product, business or delivery address. Filter by status or an inclusive date range, then page through results. Dates use Phnom Penh time. The filters apply to SQL merchant orders.
- Open `/security` to change a password or generate a one-time recovery code with the current password. Save the code privately. A new code replaces the previous one. The saved code expires after a year.
- Choose **Forgot password** on the sign-in page or visit `/recover`. Enter the account phone number, code and a new password of 12–128 characters. A successful reset invalidates earlier sessions. Customers, merchants and drivers can use this flow.
- If the code is lost, a super administrator can verify the owner separately and issue a 15-minute code in the admin user section. The reason is audited. Share the code privately with the verified account owner. This app sends no SMS or email. Administrator accounts retain their separate password flow.

## 2. Reviews, schedules and fares

Use the weekly schedule editor to set store hours in Phnom Penh time. A shift can end on the next day. The server checks availability at quote and checkout. Blank hours and older free-text descriptions leave ordering unrestricted. GrabRide merchant hours appear on the map.

After delivery, the customer can review the merchant and each purchased item once. The storefront and product details show public feedback. After a completed ride, use **My rides** to review the assigned merchant or driver.

Standard rides use straight-line distance and the selected vehicle. The server calculates and stores the USD fare. Existing bookings keep their recorded fare. These estimates exclude road routing, traffic and surge pricing.

| Vehicle | Base | Per km |
| --- | ---: | ---: |
| Motorcycle | $0.75 | $0.35 |
| Rickshaw | $1.25 | $0.55 |
| Classic | $2.00 | $0.85 |

## 3. Dispatch and tracking

1. Use the admin driver section to onboard a separate customer account with no bookings, wallet balance or pending top-ups. Sign in again as that user to open `/driver`. The dashboard shows matching ride requests, food delivery requests and gross totals for completed work. Accepting a ride reveals the rider’s phone number until the assignment ends.
2. Accept a GrabFood order as the restaurant and request a driver. The driver claims the job. The restaurant marks the food ready, then the driver confirms pickup, optionally shares location and enters the customer’s PIN at delivery. The delivery address and contact appear after assignment. Cash orders show the amount to collect.
3. Keep the driver page open and grant browser location permission on HTTPS or localhost. The customer can follow the latest shared point in **Orders**. Ending the delivery clears the location.
4. GrabExpress couriers receive in-app alerts for new requests. Customers receive updates on parcel and stop progress. The site polls while open. First load records the current state to avoid replaying old alerts.

## 4. Partner wallet, refunds and invoices

Open `/wallet` as a customer and use **Merchant orders**. This SQL wallet pays for GrabFood and GrabExpress partner orders in USD. The separate sample restaurant wallet is for the demo catalogue. Demo SQL credits and live SQL credits also have separate balances.

In Development the default SQL wallet mode is `Demo`. Select a top-up, choose USD or KHR and use **Simulate payment**. A development QR cannot transfer funds. Choose **Wallet** at partner checkout. Cancellations and merchant rejections automatically return wallet payments. On a delivered wallet order, request a full refund or select a single paid item with a reason. Group payments require a full refund. Approval credits the original wallet once. Cash, card and ride payment simulations have no bank refund flow.

Open the order invoice and print it or select **Save as PDF** in the browser print dialog.

### Optional Bakong setup

Keep the following values in API user secrets or deployment secrets. The frontend needs no payment token.

| API configuration | Purpose |
| --- | --- |
| `Bakong:Mode` | `Live` explicitly enables the live integration |
| `Bakong:Account` | Recipient Bakong account ID |
| `Bakong:Name` | Display name, up to 25 printable ASCII characters |
| `Bakong:City` | City, up to 15 printable ASCII characters, defaults to `PHNOM PENH` |
| `Bakong:Token` | Server-side API token |

The server builds a five-minute individual dynamic KHQR and checks the [Bakong transaction API](https://sit-api-bakong.nbc.gov.kh/document) for the issued QR. It validates the recipient, amount, currency and transaction hash before crediting the ledger. Closing a live dialog leaves payment verification available through **Check payment**. The app polls while open and offers manual checks. The running API also checks pending top-ups in the background as described in step 9. Before using real funds, verify the account and settlement process with the provider. Automated tests use an SDK sample and simulated responses.

## 5. Merchant approval, support and reporting

- In the admin merchant section, review each application and record the approval or rejection reason. The merchant can refresh its status. Approval enables public listings and dispatch. An administrator can reconsider a declined application.
- A signed-in user can open a ticket at `/support` and read the reply there. Use the admin support queue to reply and resolve it. Use the refund queue for wallet decisions. Viewing and managing queues require separate permissions.
- Analytics covers 7, 30 or 90 days and exports CSV. Bookings group by creation date in Phnom Penh time. Completed value includes merchant orders, ride fares and parcel fees. Approved wallet refunds reduce the total for the original order day. This report measures booking value, including simulations, and does not reconcile bank settlements.

## 6. Booking retries and dispatch problems

- The web client sends a unique request ID on checkout, ride and parcel booking, guest checkout and top-up creation. For up to 24 hours, a retry with the same ID and input returns the previous receipt. A new, confirmed checkout creates a separate order. Keep API data protection keys available across restarts so the API can read protected receipts.
- Immediate ride requests expire after 15 minutes. The API checks periodically and blocks late acceptance. The customer sees **Expired** in the ride history.
- Before food pickup, a driver can release the job and another driver can claim it. The merchant or an administrator can initiate reassignment in **Food orders**.
- After pickup, a driver can report a failed delivery. The store or administrator confirms the return once the food is back. The store can request another driver or reject the order to restore the stock and refund a wallet payment. The driver is released when the return is confirmed.
- In admin **Reviews**, moderate store, product and merchant ride feedback with a reason. Hidden reviews are omitted from public averages and comments.

## 7. GrabExpress parcel options

Use `/express/send`. Instant and scheduled deliveries support motorcycles, rickshaws and cars. Same-day uses a motorcycle. Limits are 10 kg, 30 kg and 50 kg respectively. A large parcel requires a rickshaw or car. The selected vehicle must match the approved courier's setting under **Store availability**. The existing courier vehicle defaults to motorcycle.

Each recipient can owe up to $200 cash on delivery. The quote shows collection fees and simulated insurance. Cash owed to the sender is separate from the delivery fee. The courier records collection, verifies the recipient’s PIN and records a payout when the sender has received the cash. This is a record of an offline exchange. Insurance tiers are demo price options only.

Failed stops stay visible on the courier dashboard. Retry with a new PIN or confirm the parcel and any collected cash were returned. The sender can see each stop’s result. A partially failed delivery retains its failed summary until all stops have been delivered.

## 8. Catalogue, availability and scheduled food

The listing editor supports a main image, up to five extra images and twelve named variants. The standard item and each variant have their own price and stock. A quantity change at checkout updates only the selected option. Use a product detail page to switch images, choose an option and add it to the cart.

In **Store availability**, pause ordering until a Phnom Penh date and time, or clear the field and save to resume regular hours. The storefront shows availability. At GrabFood checkout, a signed-in customer can schedule delivery from 15 minutes to seven days ahead. The server checks opening hours and pauses for that time, reserves stock and charges the chosen payment at booking. Dispatch opens 30 minutes before the scheduled time.

## 9. Commissions and payouts

1. In admin **Payments**, a super administrator can set the commission on future completed wallet sales. It starts at **0%** until explicitly configured. The base is the discounted merchandise amount. Delivery fees are excluded.
2. The store receives the merchandise amount less commission. The assigned driver receives the delivery fee. For self-delivery, the store receives that fee. Sales are recorded going forward. Cash, simulated card and ride payments create no wallet payout balance.
3. Open `/earnings` as a merchant or driver to request a full balance payout. The super administrator can reject with a reason or record an already completed transfer with its reference. The app does not transfer money to a bank. Demo and live balances are separate.
4. The finance view exports aggregate wallet sales, commissions, refunds and net partner earnings by date window. Refunds reverse the original allocations. After a payout this can leave a negative balance that offsets future earnings. A pending payout must still be covered before it can be marked paid.
5. The API checks for expired bookings and demo top-ups every 30 seconds. A separate job checks up to 25 pending live Bakong transactions per batch, starting roughly every 30 seconds or when the previous batch finishes. If the provider is unavailable, the job leaves those payments pending and continues through the queue before retrying them. The admin view lists pending verification items. Use the provider’s own records to reconcile any unresolved payment before taking action.

## 10. Messages, alerts and rewards

- Open `/messages` from Profile, the merchant dashboard or the driver dashboard. Messages are shared by signed-in participants in the active booking. Guest bookings have no chat. SignalR refreshes open conversations when new messages arrive. A two-second timer also checks visible conversations. Completed bookings close the conversation. The maintenance worker removes messages older than 30 days.
- **Enable push** requests permission for that browser over HTTPS or localhost. Order, ride and parcel status updates, new merchant orders and chat notifications are queued by the API. The service worker opens the relevant page. The user can disable alerts in the same screen.
- For stable push across restarts, supply a VAPID key pair and contact URI through API secrets `Push:PublicKey`, `Push:PrivateKey` and `Push:Subject`. Keep the private key on the API host. Development generates temporary keys when configuration is absent. Re-enable push after restarting a development server with temporary keys. Other environments require configuration. Actual delivery depends on browser and provider support.
- Customers can open `/rewards` and share an invitation code privately. A new customer can enter one code before their first partner order. Both receive 25 points on the first qualifying delivery. Customers earn one point per whole USD of merchandise after discounts. At partner checkout, 100 points buy a $1 discount on eligible merchandise. Cancellation restores redeemed points. An approved full refund reverses the related points, including referral bonuses. A reversal can make the points balance negative if rewards have already been spent.

## 11. Food handoff, parcel photos and scheduled rides

### GrabFood

1. Open **Store availability** in an approved restaurant dashboard. Set the pickup point using a landmark, coordinates or device location and save. A GPS address already saved in the profile works automatically. A restaurant without coordinates keeps the $1.50 default fee. Sample restaurants retain their existing demo flow.
2. Add a published restaurant product to the cart. Enter the address and use device location, a landmark or coordinates to set the delivery point. Check the distance, fee and estimated arrival. The demo charges $1 plus $0.30 per straight-line kilometre before promotions. It estimates 20 minutes for preparation and three minutes per kilometre for travel, with at least five minutes for travel. Stores without a pickup point use 15 minutes of travel time.
3. In **Orders**, choose the preparation time and accept. Request a driver or deliver the order yourself. Mark the food ready before pickup. The customer's **Orders** page shows preparation progress, pickup readiness and the estimated arrival in Phnom Penh time. Scheduled orders open for dispatch and pickup 30 minutes before delivery.
4. Once the food is on the way, the customer sees a six-digit PIN. Share it only at handoff. The driver or self-delivering restaurant enters it to finish the order.
5. To try expiry, leave a new immediate order pending for 15 minutes with the API running. The periodic worker cancels it, releases stock and returns any wallet payment and redeemed points. For scheduled food, the response deadline is the later of 15 minutes after ordering and 15 minutes before delivery. Older pending orders from before the migration are excluded from automatic cancellation.

### GrabExpress

An assigned courier can attach a JPG, PNG or WebP up to 2 MB when confirming pickup and each successful drop-off. Existing PIN and cash collection steps still apply. In **My deliveries**, choose **View proof photo** under the corresponding pickup or stop. Access is limited to the sender and assigned courier.

### GrabRide

On **Ride**, choose a pickup time 30 minutes to seven days ahead in Phnom Penh time. Guests and signed-in customers can schedule. Leave the field empty for immediate pickup. Driver matching opens 15 minutes before pickup. Drivers and ride merchants can accept during that window and start at the scheduled time. Pending requests expire 15 minutes after pickup. A booking does not guarantee a driver.

## 12. Advanced shopping and dispatch

Use separate browser sessions for the customer, merchant and driver. The features below use products published by approved merchants. Run `npm ci` in `frontend` to install the SignalR client.

### Customize a product

1. Open **Merchant → Listings** and edit an item. Under **Optional add-ons**, add up to 12 options. Prices are in USD and can be zero.
2. For example, give “Less sugar” and “No sugar” the group “Sugar”. Leave the group blank for “Extra pearls”. Save the listing.
3. As a customer, open the product details. Choose one sugar level and add pearls. Change the sugar level and add another serving. The cart keeps these as separate lines. Both use the same stock for the selected size.
4. The API verifies each selection, recalculates the price and saves the chosen names and prices on the receipt. Reordering checks the current menu. If a saved choice disappears, the cart removes that line and alerts the customer.

### Follow stock changes

Set a low-stock threshold in the listing editor. The default is five units. A threshold of zero alerts only when sold out. The same threshold applies separately to the standard product and every variant.

Open **Listings → Stock history** to see the last 50 changes and the number of units restocked over 30 days. The history starts when the migration is applied. Checkout reserves stock, and cancellation or rejection releases it. Manual increases count as restocks. Changing from unlimited to tracked stock records an opening balance.

Try setting stock to three and the threshold to two. Buy one unit, check the merchant warning, then cancel the pending order. The balance should return to three. Merchants who enable browser alerts can also receive low-stock push notifications.

### Find nearby jobs

Open `/driver` as an available driver and choose **Use my location** on HTTPS or localhost. Each job list puts the nearest known pickups first and shows straight-line distance. New immediate rides and food dispatch requests can highlight a suggestion for an available driver within 10 km based on travel time, kitchen readiness and recent workload. Rides also require a matching vehicle. Other eligible drivers can still claim the job. Scheduled rides appear in the normal dispatch window.

The browser requests a position every minute while the driver page is visible. The API holds it in memory for two minutes. **Stop matching** clears it immediately when connected. Active delivery location sharing is a separate control.

### Watch live updates

Place an order with the merchant dashboard open. Accept it and send a chat message from the other session. Signed-in views receive refresh signals through `/api/live` and request the latest data using the normal authenticated endpoints. SignalR uses long polling through the existing frontend proxy. Regular refresh timers continue when the connection drops.

The demo uses a single API process. Restarting it clears driver matching positions. Separate API instances would need shared matching state and a SignalR backplane for cross-instance updates.

### Try personalized recommendations

Open the home page as a customer. New accounts see popular and newly published items from open shops. After delivery, **Picked for you** ranks products using the latest 100 delivered order lines, purchases from the same categories and merchants, and the last 30 days of sales. Approved refunds are excluded. The section stays hidden when there are no eligible products.

## 13. Group lunch, parcel routes and restocking

### Share a GrabFood order

1. Sign in with separate customer accounts in two browser profiles. Top up both demo wallets under **Wallet → Merchant orders**. Use an approved GrabFood partner with published food, such as a $4.50 dish and sufficient stock. Group orders use the SQL merchant menu.
2. Open **Food → Group orders**, choose a restaurant, enter a display name and delivery address, and create the group. A restaurant with a pickup point also needs a destination pin. Each group accepts 2–10 customers for two hours.
3. Share the QR or copy the link privately. For a phone, the host must open the website using a shared network address first. A localhost QR points back to the scanning device. People who join can see the shared address, display names and selected items.
4. Each person adds their food on the group page. The host selects **Lock cart & split bill**. Each member pays for their items, with an equal share of delivery and a proportional share of automatic discounts. Rounding distributes any extra cents. Two $4.50 meals with a $1.50 fee cost $5.25 each before discounts.
5. Each person reviews their share and selects **Approve wallet payment**. The final approval places one restaurant order and charges all wallets in one transaction. Earlier approvals hold no money or stock. If prices or availability change, reopen the cart and lock it again. Reopening clears all approvals. If a wallet is short, top it up and retry.
6. Members reopen **Orders → Group orders** for the order status and any location shared by the driver. The host has the receipt, PIN, chat, loyalty credit, cancellation and refund controls. Cancelling while pending, rejection, expiry without restaurant acceptance, and approved full refunds return each person's original payment to their wallet.

Group checkout uses one restaurant, immediate delivery, USD wallets and automatic promotions. Manual codes, scheduled times and reward redemption remain in individual checkout.

### Optimize parcel stops

On **Express → Send a parcel**, add two to five recipients. Try Independence Monument as pickup, then Phnom Penh Airport and Royal Palace. **Apply route** puts the closer palace first. Each parcel keeps its contacts, weight, address and collection amount. **Restore original order** undoes the change. Check the fare before booking. The app compares up to 120 sequences using the same straight-line distances as the tariff, with a fixed pickup and no return leg. Road conditions and traffic are outside this estimate.

### Plan restocking

Open **Merchant → Listings**. For each published product with tracked stock and each variant, the report uses delivered units during the past 30 days and excludes approved refunds. A product with 30 sales, four units remaining and a threshold of five shows four days of coverage and a suggested eight-unit restock. This covers the next seven days plus the threshold. A dash means there is no recent sales rate. The estimate never changes inventory automatically.

## 14. Shopping and dispatch demo

Apply the `MultiStoreCheckout` migration on the API host. It adds a nullable checkout reference and an index to merchant orders. Use separate browser profiles for customers, the restaurant and drivers. Use the development wallet for the walkthrough.

### Compare prices with the shopping assistant

Open **Home → AI shopping assistant** or `/assistant`. Try “I’m hungry”, “Under $5”, “Compare prices” and “Show more”. Choose **Start over** to clear the conversation. Try “Compare burgers” or “rice under 20,000 KHR”. Select a product for options or add a standard item directly from its card.

A small Naive Bayes classifier runs in the browser for meal, dessert, drink and electronics requests. Product names, descriptions and store names help rank more specific requests. Each turn checks up to 240 recently updated partner listings. The assistant uses available standard items from open stores. It compares listed unit prices before delivery and promotions. It keeps up to six turns in the tab and requires no model key. The assistant can filter and compare products. The customer controls additions and payment.

### Pay once for multiple stores

1. Sign in as a customer. Add published products from two different partner storefronts to the cart. Sample restaurant menus have a separate checkout. Guests keep the single-store flow.
2. Open **Cart**. Review each store’s items, discounts, delivery fee and total. Enter a shared address such as **House 12, Street 271**. If a restaurant has a pickup pin, also choose a delivery point. The optional note goes to all stores.
3. Choose **Pay**. A demo wallet shortfall leaves every order, stock count and balance unchanged. Top up under **Wallet → Merchant orders** and retry.
4. In **Orders**, find the matching payment reference on separate receipts. Cancel one pending order. Only that store’s stock and payment return. The remaining orders keep their own statuses, chats, PINs where applicable and refund controls.

Multi-store checkout supports two to four different stores, up to 30 cart lines, immediate delivery, USD wallet payment and automatic promotions. Only the first store can receive a first-order discount. Manual coupon codes, reward redemption and scheduling remain in single-store checkout. The API quotes each basket at `POST /api/orders/multi/quote`, checks the confirmed totals again at `POST /api/orders/multi` and commits all reservations with one debit. The booking retry key applies to the entire purchase.

### See demand and compare driver suggestions

An available driver can see **Live pickup demand** at `/driver`. Administrators with order viewing access see it under **Orders**. Ride counts additionally require ride viewing access for administrators. Create pending rides or ask for a driver on accepted food orders. The map groups open pickups in roughly two-kilometre cells and refreshes every 15 seconds while visible. Switch between services or select one of the busiest areas to center the map. Restaurants without pickup coordinates count separately. Street tiles need internet access. Area counts and nearby Phnom Penh landmark names work without tiles.

Enable **Use my location** on two available driver accounts before placing a new ride or requesting food dispatch. Only fresh positions within 10 km qualify. Rides also require a matching vehicle. The app estimates travel at 24 km/h for motorcycles, 17 for rickshaws and 20 for cars using direct distance. Suggestions account for kitchen readiness, unnecessary waiting and a two-minute penalty per completed job in the last hour, capped at six minutes. Other eligible drivers can still accept. Actual road traffic is outside this estimate.

### Combine two deliveries

Set one restaurant’s pickup to 11.563, 104.921. Place two immediate food orders with delivery points at 11.580, 104.921 and 11.585, 104.921. Accept both, request a driver for each and mark both ready. On **Driver**, look for **Two ready orders · one pickup**. Compare the estimated distance saved and combined delivery fees, then choose **Accept both deliveries**.

The server considers pairs from the same restaurant in the available job list. The two destinations must be within 2 km of each other, add at most 1 km to the second customer’s direct trip and save at least 0.1 km in total. These are straight-line estimates. The claim endpoint rechecks availability before assigning both together. Confirm each pickup, follow the nearer stop first and complete each handoff using its own PIN. Each delivery has separate cash collection, tracking and issue controls. A failed handoff still requires return confirmation. Delivering or releasing just one order leaves the driver busy until the other assignment ends.

## 15. Sessions, ride safety, SQL restaurants, Claude assistant and browser tests

On the API host, run `dotnet ef database update --project backend` from the repository root and restart the API. The `RefreshSessions` and `RideSafety` migrations only add tables and columns, so existing accounts, rides and orders are kept. Run `npm ci` in `frontend` as well, because it adds the Playwright test runner.

### Stay signed in

Sign in, close the tab and open the site in a new tab. You are still signed in. The 30-minute access token stays in the tab. An HttpOnly cookie (`grab_rt_<account>`) renews it quietly. The cookie is replaced on every use and lasts 14 days without use, or at most 30 days after you signed in. If an old cookie is used again more than 30 seconds after it was replaced, that sign-in is ended on every device. **Log out** revokes the cookie on the server. A password change or role change also ends existing sign-ins.

### Ride cancellations, no-shows and SOS

1. **Cancelling.** A passenger can cancel for free:
   - while no driver has accepted;
   - for two minutes after a driver accepts;
   - when the driver is late (more than 10 minutes after accepting, or 5 minutes after a scheduled pickup);
   - on a scheduled ride, until 5 minutes before pickup.

   Otherwise the fee is $0.50 for a motorcycle, $0.75 for a rickshaw and $1.50 for a car, never more than the fare. **Cancel ride** shows the exact fee and asks for a confirmation. If the fee changes while the dialog is open, for example because the free minutes ran out, the API refuses the cancellation and the dialog shows the new fee. The fee comes from the demo wallet and goes to the driver. If the wallet is short, it is added to the next ride. It is removed again if that ride is cancelled too.
2. **No-show.** The driver chooses **I've arrived at the pickup point**. If they shared a location in the last two minutes, it must be within 0.5 km of the pickup. After a five-minute wait (counted from the scheduled time for a later pickup), **Passenger didn't come** becomes available. A second confirmation cancels the ride and charges the passenger the fee.
3. **SOS.** The red **SOS** button shows during a ride and for 30 minutes after it ends. It lists the Cambodian emergency numbers: police 117, ambulance 119 and fire 118.
   - **Alert the safety team** sends the position first without GPS, then updates it with the GPS fix. Pressing again sends a newer position.
   - Passengers can also share a live trip link, or call or text the emergency contact saved under **Profile → Emergency contact**.
   - The driver or passenger on the other side is never told.
4. **Handling alerts.** Administrators with ride viewing access see the alerts under **Admin → Rides**, refreshed every 10 seconds, with a map link. Administrators with ride management access can acknowledge an alert, or resolve it with a note. Each action is recorded in the admin audit log.

### Sample restaurants in SQL

In Development, the API adds the six sample restaurants to the database on startup:
- menus, sizes, add-on groups and photos;
- their deals: 20% off a first order at Golden Noodle House, free delivery at Rice & Co., and buy 2, get 1 free at The Sweet Spot.

Existing restaurants are left alone, and later starts skip them. **Food** now lists every approved restaurant from `GET /api/merchants/stores`. Ratings come from real reviews and show **New** until the first one. Old `/store/<slug>` links (favourites, receipts, search) redirect to the matching `/partners/<id>` storefront. Orders, stock, kitchen tracking and refunds work as for any partner.

- The owners' phone numbers are `+85510900001` to `+85510900006`. To sign in as an owner and run the kitchen, set a password first with `dotnet user-secrets set SampleCatalog:OwnerPassword '<12-128 characters>' --project backend`, then restart the API. Without it the owner accounts have random passwords nobody knows.
- Set `SampleCatalog:SeedOnStartup` to `false` to skip seeding. It is off by default outside Development.

### AI shopping assistant with Claude

**Home → AI shopping assistant** (`/assistant`) asks Claude Opus 5.5 (`claude-opus-5-5`) on the API. It uses the Messages API tool runner of the official Anthropic C# SDK, with two tools that query SQL:
- `search_products` searches published products and returns prices, sizes, add-ons, stock and whether the store is open now;
- `show_products` picks the cards shown under the answer.

The cards are reloaded from the database, so prices and stock are current. Each message is answered in one to five model calls. Low effort keeps it quick.

1. On the API host, sign in once: `ant auth login   # or set ANTHROPIC_API_KEY`. The SDK reads the saved profile or the key itself. Never put a key in `appsettings.json`.
2. Reload `/assistant`. After a failed attempt the API waits up to two minutes before trying Claude again. The page badge changes from **On-device AI** to **Claude AI**.

Without credentials, or when a call fails, the API answers `503` and stops trying for two minutes. The page then answers with the on-device model, as before. Set `Assistant:Enabled` to `false` to always use the on-device model. Other settings are `Assistant:Model`, `Assistant:Effort` (`low` by default), `Assistant:MaxTokens`, `Assistant:MaxIterations` and `Assistant:TimeoutSeconds`.

Privacy and cost:
- The visible conversation (the last five exchanges) is sent to Anthropic, and the page says so. The API stores nothing and does not log message text.
- Each account can send 8 messages a minute. Guests share 30 a minute per network address; behind the Next.js proxy that is the frontend server, so all guests share it.
- Server-side refusal fallback is turned on. If a safety check declines a request, the API retries it on Anthropic's recommended fallback model within the same call. A request that is still refused gets a short polite answer.

Claude Managed Agents could host this assistant instead. Anthropic would run the loop and the sandbox, and it is in beta. The Messages API was chosen because the only tools are database lookups inside our API.

### Browser tests and CI

Run the browser tests from `frontend` with `npm run e2e`. Run `npx playwright install chromium` once beforehand. Each run:
1. builds the API in the temp folder and the site into `.next-e2e`;
2. starts them on ports 5100 and 3100, so a normal dev setup on 5000 and 3000 keeps running;
3. creates a throwaway `GrabPlatformE2E_<id>` database, which the API migrates and seeds on startup;
4. runs every test at desktop and phone (Pixel 7) sizes;
5. drops the database.

The tests cover the SQL restaurants, deals, filters, old links and adding to the cart; staying signed in after a reload and in a new tab; the on-device assistant; and cancelling a ride with the free-cancellation notice.

- By default the run signs in to SQL Server on `localhost` with Windows authentication. Set `GRAB_E2E_SQL_SERVER='localhost\MSSQLSERVER01'` for a named instance.
- Set `GRAB_E2E_SQL_CONNECTION` to use a SQL login instead. It names the server and login only, without a database.
- `E2E_SKIP_BUILD=1` reuses the last site build, and `GRAB_E2E_KEEP_DATABASE=1` keeps the database to look at afterwards.
- If a run stops before its servers are up, its `GrabPlatformE2E_<id>` database can be left behind. Drop it with `dotnet run e2e/drop-database.cs -- "<connection string with Database=GrabPlatformE2E_<id>>"`. The script refuses any other database name.

`.github/workflows/ci.yml` runs on pushes to `main`, on pull requests and on demand:
- the API tests, against a SQL Server 2022 container (`GRAB_TEST_SQL_CONNECTION`);
- the frontend lint, type check, unit tests and production build;
- then the Playwright tests against a second container.

Reports are uploaded when a job fails.

## 16. Live operations and dispatch

Restart the API and frontend with the migrations from section 15 already applied. This phase needs no new migration or provider key. For the demo, open separate browser profiles for an administrator, a customer and two drivers.

### Follow a booking

1. Sign in to `/admin?section=live`. The console refreshes every five seconds while visible. Each layer uses its own viewing permission. Rides also grants the SOS layer. Order management is required to change the GrabFood traffic and rain report.
2. On both drivers' `/driver` pages, select **Use my location** over HTTPS or localhost. Allow location access, keep the pages visible and use the same vehicle type. The drivers appear in **Available drivers**. Their matching positions expire after two minutes. **Stop matching** clears the position.
3. Book a ride within 10 km of both drivers for their vehicle type. Alternatively, accept a food order as its restaurant and request a driver. The restaurant must have a pickup location. Scheduled rides open 15 minutes before pickup. Restaurants can request a driver within 30 minutes of scheduled delivery.
4. The selected driver sees a 30-second offer. Choose **Pass** or wait for it to expire. The next available eligible driver gets an offer. Accept it and watch the queue change. Each driver has at most one active offer. The app tries each driver once per open job. The normal jobs list, batch acceptance and merchant dispatch stay available throughout. SQL checks the current job and driver when someone accepts.
5. Share the assigned driver's location on the trip. Select a map marker to see records in that area or choose a location in the queue to zoom in. **Open record** goes to the matching admin table. **SOS alerts** opens the safety queue. A missing location leaves a record in the list. Street tiles require internet access.

### Read the estimates

GrabFood uses preparation time, scheduled delivery and distance. For each restaurant it compares the original delivery estimates at pickup with completion times on similar unscheduled deliveries in the last 30 days. It checks up to 500 recent deliveries across the restaurants in the request, takes up to 40 comparable trips per restaurant and needs at least three valid samples to apply a bounded median correction. GPS fixes less than 30 seconds old replace the full trip distance with the remaining straight-line distance. The estimate is separate from the stored delivery target. Collection orders keep their collection times.

Under **GrabFood road conditions**, a dispatcher can report traffic and rain for the city. Busy traffic adds 20% to the travel time, heavy traffic adds 50%, and rain multiplies the result by 1.15. Choose normal traffic and clear rain to remove an adjustment. Reports expire after an hour and changes appear in **Activity log**. These are manual inputs. GrabRide uses a fresh GPS fix, vehicle speed and remaining stops to estimate arrival at pickup or the destination.

### Map and service limits

- The map shows approximate 550 m areas. It uses a recent shared GPS point when available and labels the pickup when GPS is absent or stale. Each layer displays up to 200 records. No addresses, contact information, PINs or SOS messages are returned by the map endpoint.
- The delay filter flags unmatched rides five minutes after the requested time, late ride pickups, late food delivery or preparation, parcel pickups over 15 minutes late and missed recipient windows. Incidents include unresolved SOS reports, food delivery problems and failed parcel stops.
- Matching runs when dispatch changes and every five seconds. It considers travel, time until pickup, recent workload and how long the booking has waited. Nearby positions, offer history and active road reports live in memory on one API host. A restart clears them. Assignments and audit records remain in SQL.
- `GET /api/driver-jobs` returns the current offer and server time. `POST /api/driver-jobs/offers/{offerId}/pass` passes the caller's current offer. `GET /api/admin/live-operations` returns the permitted layers. `POST /api/admin/live-operations/conditions` takes `traffic` (Normal, Busy or Heavy) and a boolean `rain`.
- Run `dotnet test tests/Grab.Api.Tests` from the project root. In `frontend`, run `npm run e2e -- dispatch.spec.ts` for the driver and admin flow on desktop and mobile. The browser tests create the administrator in the disposable test database.
