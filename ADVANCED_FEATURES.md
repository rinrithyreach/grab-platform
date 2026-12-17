# More services

Use the **More services** shortcut on Home or visit `/plus`. The menu follows your signed-in role. Customers, approved restaurants, Express couriers and administrators use separate accounts. Extra screens currently use English and USD. Enter schedules in Phnom Penh time.

## Setup for another clone

Run `dotnet ef database update --project backend` on the SQL host through `AdvancedPlatform`. Restart the API with `dotnet run --project backend`. Run `npm ci` in `frontend` for the QR decoder, then `npm run dev` or the existing team command. Use the development demo wallet. The extra payment features do not transfer bank funds.

## GrabRide

Open **Ride → Multi-stop, shared or recurring rides** or `/plus/trips`. Choose distinct landmarks. Check the fare and confirm. Standard Ride booking keeps its existing distance tariff.

| # | Function | Try it |
|---|---|---|
| 1 | Surge pricing | Compare immediate estimates as pending requests exceed available drivers of the same vehicle type. Each unmatched request adds 10 percentage points up to 50. Pickups during 07:00–08:59 or 17:00–18:59 add 15 points. |
| 2 | Multi-stop trips | Add up to three intermediate stops. Start the ride, follow each navigation target and confirm stops in order before completion. |
| 3 | Shared Classic | Two customers choose sharing, Classic, identical pickup and destination landmarks, and immediate pickup. The second customer must join before a driver accepts. Both see their cash shares in Trip planner. Without a match the first customer pays the full fare. |
| 4 | Road fares | Select road routing. The API sends coordinates to an OSRM driving router. Set the API configuration key `RideRouterUrl` to use your own router. The default is the public OSRM demo. An unavailable route shows a direct-distance fallback. Live traffic is excluded. |
| 5 | Recurring rides | Schedule the first pickup 30 minutes to seven days ahead. Create up to seven daily or weekly requests. These are separate bookings at the confirmed rate. Each dispatches in its own window. |
| 6 | Pickup PIN | On a new signed-in web booking, wait for acceptance. The rider sees the six-digit PIN and the assigned driver must enter it to start. Existing and guest bookings keep their original flow. |
| 7 | Share a trip | The booking owner creates or revokes a six-hour tracking link in Trip planner. Position appears when shared by the driver. Completion and cancellation end access. |

## Shopping and food

Use published partner products for these workflows. Sample stores have their own cart.

| # | Function | Try it |
|---|---|---|
| 8 | Meal planning | In `/plus/shopping`, enter a seven-day food budget and optional keywords. A nearest-neighbour ranking uses recent delivered dishes, menu text, availability and variety. Delivery fees are separate. Check ingredients with the restaurant. |
| 9 | Replacements | Open **Find replacements** after a rejected order or when products sell out. Compare alternatives ranked by title, category and price. Choose an item yourself. |
| 10 | Restaurant pickup | Choose collection at single-store checkout. Select the main restaurant or an open branch. The store accepts, marks ready, then verifies the customer's PIN at the counter. There is no driver or delivery fee. |
| 11 | Kitchen capacity | Set an order limit per 15-minute slot in `/plus/kitchen`. Each booking adds to the prep delay and a full slot rejects further bookings. Zero disables the limit. |
| 12 | Prepaid meals | Choose a scheduled GrabFood order, select demo wallet and turn off point redemption. Repeat two to seven times daily or weekly. The entire series must qualify for the same price and available stock. The wallet pays upfront. Cancel individual pending orders in Orders. There is no renewal. |
| 13 | Basket comparison | Enter up to three product keywords and a landmark. The app checks up to 240 listings and the three lowest listed prices per keyword. It compares server quotes for eligible combinations and first-store promotions. Start with an empty cart and use the same landmark at checkout. |
| 14 | Item refunds | In Orders, choose a full refund or one paid line of a delivered wallet order. The line credit is proportional to discounted merchandise and excludes delivery. Admin → Wallet refunds decides the request. Approval adjusts the wallet, earnings, commission and earned points. Only one request is allowed per order. Group payments require full refunds. |

## GrabExpress

| # | Function | Try it |
|---|---|---|
| 15 | QR handoffs | Open a parcel in Deliveries and show the stop label. The assigned merchant opens `/plus/scan`, reads a photo of the QR label, then confirms it before pickup and again at the current drop-off. These optional scans supplement the usual PIN and cash checks. |
| 16 | Recipient tracking | Create a separate link for each stop. It expires after 48 hours or when revoked. Anyone with the link can see that stop's progress and set a preference before pickup. GPS appears only during that recipient's leg when shared. Keep links private. |
| 17 | Bulk booking | Download the CSV template from `/plus/bulk`. Use one pickup and one to eight rows, preserving phone zeros. Review the fares and confirm the contents. Each row creates an independent instant motorcycle booking, up to 10 kg. If a booking fails, retry on the same page to skip successful rows. |
| 18 | Damage claims | After delivery or return, submit a reason, amount and JPEG up to 1 MB. The demo limits are $25 Basic, $100 Standard and $200 Premium. Admin → Wallet refunds → Parcel insurance claims opens evidence and decisions. Approval credits the sender's demo wallet once. |
| 19 | Delivery windows | The recipient selects a preferred interval of at least 15 minutes before pickup via the private link. The API compares remaining stop sequences using straight-line travel, waiting and predicted lateness. It preserves the booked fare. Windows are preferences. |

## Wallet, restaurants and reporting

| # | Function | Try it |
|---|---|---|
| 20 | GrabUnlimited | Activate one month for $4.99 in `/plus/wallet`. Eligible partner purchases receive free delivery and 5% off discounted merchandise. No automatic renewal. |
| 21 | Wallet transfer | Another customer shows their account QR. Scan the image or enter their ID, verify the destination and send $0.01–200 in demo credits. |
| 22 | Gift cards | Select gift card, include a message and send. The intended recipient redeems it once in their gift inbox. |
| 23 | Best coupon | Select **Apply best eligible coupon** at single-store checkout. It compares merchandise and shipping savings after automatic promotions and membership delivery benefits. |
| 24 | Branches | Add pickup locations, pause or resume them, and compare 30-day sales. Branches share the restaurant's menu, inventory, availability and capacity. |
| 25 | Ingredients | Enter stock in fixed units and link each ingredient to products. Checkout reserves recipe quantities and snapshots cost. Cancellation restores the original units even if the recipe has changed. |
| 26 | Suppliers | Enter supplier, threshold and reorder batch per ingredient. Low stock generates an internal purchase order. Arrange supply separately and click **Receive stock** when it arrives. |
| 27 | Profit and loss | Record operating expenses in Restaurant. Review delivered merchandise net of refunds, ingredient cost, recorded commissions and other expenses over 30 days. |
| 28 | Retention | In Admin → Analytics → Insights, compare repeat purchases and the share of the previous 30-day buyer cohort that returned in the latest 30 days. |
| 29 | Demand forecast | View tomorrow's estimated bookings by service, pickup area and hour. Estimates weight eight matching weekdays by recency and omit areas without matching history. |
| 30 | Shopping activity | Insights counts signed-in product views, distinct customer/product additions, subsequent checkouts and outstanding pairs. These are estimates of abandonment. Shopping events expire after 90 days. |

## Verification

From the repository root run `dotnet test tests/Grab.Api.Tests` with a local SQL Server available. Tests create disposable databases. In `frontend` run `npm test`, `npm run lint` and `npm run build`. With the frontend and API running, `npm run smoke` checks routes, the API proxy and storefront images.
