# GarmentsPOS

Point of Sale and business management system for garment retail: catalog with size/colour variants, purchasing and supplier portal, goods receiving with inspection, warehouse inventory, POS checkout, payments, returns, cash registers, expenses and reports, with five role-based areas (Admin, Manager, Sales Employee, Inventory Officer, Supplier).

> **Status:** foundation phase. See [DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md) and [TASK_BACKLOG.md](TASK_BACKLOG.md).

## Tech stack

ASP.NET Core MVC (.NET 10 LTS) · EF Core 10 · ASP.NET Core Identity · SQL Server 2022 · Bootstrap 5 · Chart.js · xUnit v3

## Prerequisites

- .NET SDK 10.0.100 or later in the 10.0 band (`dotnet --list-sdks`)
- Docker Desktop (SQL Server runs in a container; needed from the database task FND-03 onward)

## Getting started

```bash
git clone https://github.com/trrahad007/GarmentsPOS.git
cd GarmentsPOS
dotnet build GarmentsPOS.slnx
dotnet test --solution GarmentsPOS.slnx
dotnet run --project src/GarmentsPOS.Web
```

Then open the URL printed in the console. `GET /health` returns `Healthy` when the host is up.

## Quick start on a Mac

Double-click **`tools/Start GarmentsPOS.command`** in Finder (or run `tools/start-dev.sh`). It:

1. starts Docker Desktop if needed and creates or starts a dedicated `garmentspos-sql` SQL Server 2022 container (on port 1433, or the next free port if another SQL Server already uses it), with a random password kept in User Secrets;
2. stores the connection string in User Secrets, unless you already set `ConnectionStrings:Default` yourself, in which case it uses yours;
3. runs the app on http://localhost:5126 (or the next free port), which migrates the database and seeds the demo accounts, and opens it in your browser.

The manual steps it automates are below.

## Database setup (development)

1. **Start SQL Server 2022 in Docker.** On Apple-silicon Macs, enable *Docker Desktop → Settings → General → Use Rosetta for x86_64/amd64 emulation* first.

   ```bash
   docker run --name garmentspos-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<choose a strong password>' \
     -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest
   ```

2. **Store the connection string in User Secrets** (never in `appsettings*.json`):

   ```bash
   dotnet user-secrets set "ConnectionStrings:Default" \
     "Server=localhost,1433;Database=GarmentsPOS;User Id=sa;Password=<your password>;TrustServerCertificate=True;Encrypt=True" \
     --project src/GarmentsPOS.Web
   ```

3. **Create or upgrade the database:**

   ```bash
   dotnet tool restore     # installs the pinned dotnet-ef tool
   dotnet ef database update --project src/GarmentsPOS.Infrastructure --startup-project src/GarmentsPOS.Web
   ```

In the **Development** environment the app also applies pending migrations and seeds the five roles on start-up (`Database:InitializeOnStartup` in `appsettings.Development.json`). Other environments never migrate automatically.

Adding a migration after changing the model:

```bash
dotnet ef migrations add <Name> --project src/GarmentsPOS.Infrastructure --startup-project src/GarmentsPOS.Web --output-dir Persistence/Migrations
```

A unit test fails if the model has changes that are not in a migration.

### Tests and the database

- Unit tests use in-memory SQLite and need nothing installed.
- Integration tests host the app in a `Testing` environment, so they never read your User Secrets or touch your development database.
- Integration tests under `tests/GarmentsPOS.IntegrationTests/Database` start their own SQL Server container with Testcontainers, so Docker must be running. Without Docker they are **skipped** locally; on CI (`CI=true`) they **fail** instead, so the pipeline always tests against real SQL Server.
- Layout check: with the app running in Development, `GARMENTS_DEV_PASSWORD=GarmentsDev2026 python3 tools/responsive-sweep.py http://localhost:5000` (needs `pip install playwright` and `playwright install chromium`) opens every menu page for each role at 375, 768 and 1280 px and lists pages wider than the screen and browser console errors.

### Development accounts

In the **Development** environment the start-up seeding also creates demo staff, two suppliers and one login per role (`DevelopmentSeed` in `appsettings.Development.json`). All share the development-only password **`GarmentsDev2026`**. These accounts never exist in other environments; change the password in User Secrets (`DevelopmentSeed:Password`) if you prefer.

Development seeding also adds a demo catalog: 16 garments in 155 size/colour variants (shirts, panjabi, jeans, kurti, saree, kidswear, accessories), with opening stock in Main Store and Back Store posted through the stock ledger. About one in five variants is out of stock in a warehouse on purpose, so low-stock lists have something to show. Products the shop already has under the same style code are left alone.

| Username | Name | Role | Linked to |
|---|---|---|---|
| `admin` | Tanvir Ahmed | Admin | Employee EMP-0001 |
| `manager` | Nusrat Jahan | Manager | Employee EMP-0002 |
| `sales1` | Rahim Uddin | Sales Employee | Employee EMP-0003 |
| `sales2` | Farzana Akter | Sales Employee | Employee EMP-0004 |
| `inventory` | Kamal Hossain | Inventory Officer | Employee EMP-0005 |
| `supplier1` | Shahidul Islam | Supplier | Dhaka Fabrics Ltd. (SUP-0001) |
| `supplier2` | Mahmuda Begum | Supplier | Chattogram Knitwear (SUP-0002) |

Seeding is idempotent: records are matched by code or user name, so restarting never duplicates them or resets a password you changed.

## Signing in

`/Account/Login` accepts a username or email address. Security behaviour:

- 5 wrong passwords lock the account for 15 minutes; one IP address may try 10 sign-ins per minute (`Security:LoginAttemptsPerMinute`).
- Deactivated accounts cannot sign in, and their open sessions end within 5 minutes.
- Accounts created with a temporary password (`MustChangePassword`) must choose a new password before they can open any other page.
- Every sign-in, failure, lockout, sign-out and password change is recorded in `UserActivityLogs`.

| Desktop | Phone |
|---|---|
| ![Sign-in page, desktop](docs/screenshots/sign-in-desktop.png) | ![Sign-in page, phone](docs/screenshots/sign-in-mobile.png) |

## Application shell

After signing in, each user lands on their role's dashboard. The sidebar shows only the pages their permissions allow (and only pages that exist); dashboards show only real data, with empty states until a module has data.

| Admin dashboard | Supplier dashboard | Phone navigation |
|---|---|---|
| ![Admin dashboard](docs/screenshots/admin-dashboard.png) | ![Supplier dashboard](docs/screenshots/supplier-dashboard.png) | ![Phone navigation](docs/screenshots/mobile-navigation.png) |

## Products and variants

A product is a style (e.g. *Oxford cotton shirt*, style code `OXF-001`). Its variants are the sizes and colours actually sold and stocked: tick sizes and colours and the generator creates every missing combination with a SKU such as `OXF-001-NVY-M`. Variants can carry a supplier barcode, or get an in-store EAN-13 (`200…`). SKUs, style codes and barcodes are never reused, even after removal. Inventory officers manage variants, barcodes and reorder levels; only managers and administrators change selling prices (checked on the server).

**Photos** (CAT-04): managers and administrators add up to 8 photos per product on its page (JPEG, PNG or WebP, up to 2 MB; optionally tagged with one of its colours) and choose the main one, which shows on the product list and on the POS product cards. Files are checked by their content, stored under server-chosen names in `App_Data/uploads` (setting `FileStorage:RootPath`) and only sent to signed-in staff. Back the folder up with the database.

| Product list | Variants and generator |
|---|---|
| ![Product list](docs/screenshots/product-list.png) | ![Product variants](docs/screenshots/product-variants.png) |

## Stock

Every stock change goes through one service that updates the quantity per variant and warehouse in a single database step (it can't go below zero, so two tills can't sell the same last item) and writes a permanent movement record. Before sales start, an admin or manager enters **opening stock** per product and warehouse (Inventory → Opening stock); unit costs set each variant's average cost. Once anything has been sold, opening stock closes and corrections become stock adjustments.

![Opening stock](docs/screenshots/opening-stock.png)

**Stock views** (Inventory → Stock, Low stock, Stock movements; Admin, Manager, Inventory Officer): quantities by product with low/out alerts and value at cost; a product's size × colour grid per warehouse (out-of-stock cells red, low cells amber); every variant by warehouse with its reorder level; the full movement history with filters (item, warehouse, type, dates); and a low-stock list, emptiest first. The Inventory and Manager dashboards show the same live figures.

| Stock by size and colour | Inventory dashboard |
|---|---|
| ![Stock grid](docs/screenshots/stock-by-size-colour.png) | ![Inventory dashboard](docs/screenshots/inventory-dashboard.png) |

## Purchase orders

Purchasing → Purchase orders (Admin, Manager, Inventory Officer). A new order is a draft: choose the supplier, the warehouse to deliver to and an expected date, then **Add product** puts all of a product's sizes and colours on the order (unit cost suggested from the average cost); enter quantities only for what you're buying — rows left at 0 are dropped. The server recalculates every total. **Submit for approval** locks the draft and puts it on the Manager dashboard. Orders never change stock (only received goods do) and are never deleted. Supplier confirmation and receiving follow in SUP-01/02 and PUR-04.

Managers **approve** a submitted order (optionally with a note) or **reject** it with a reason; a rejected order goes back to its creator to edit and resubmit. Admins and managers can **cancel** an open order on which nothing has been received (with a reason; the supplier is told if it had already seen the order) or **close short** a partly received one. Each decision is recorded with who and when, a version check stops two managers deciding the same order, and an optional setting (`Purchasing.BlockSelfApproval`) stops people approving their own orders. Every step sends in-app notifications (submitted → managers; approved/rejected → creator; approved/cancelled → the supplier's portal users).

| Purchase order | Approval |
|---|---|
| ![Purchase order](docs/screenshots/purchase-order.png) | ![Approval](docs/screenshots/purchase-order-approval.png) |

## Point of sale

**Sales → Point of sale** (needs an open register) is a full-screen till: products on the left, the current sale on the right (one column with a "jump to cart" bar on tablets and phones). The top bar holds the register, the barcode box (F2; the scanner's Enter adds one unit), a Dhaka clock, sales on hold, the light/dark switch and the cashier's menu. Filter by item group (pills), category, name/style/SKU (/) or "In stock only"; product cards show the main photo, price, colours and stock in the register's warehouse. Tapping a product opens a size and colour picker with the stock of each variant. The cart shows each line's photo, colour and size, a quantity stepper, an item discount (৳) and remove (or swipe left on a touch screen); below it the order discount (৳ or %), VAT included and the total. **Charge** (F9) opens the payment dialog: cash, card, bKash, Nagad or bank (references where needed), quick cash amounts, and **Split payment** for several tenders. Customers can be searched by name or mobile, or added on the spot (name and mobile; staff with `customers.manage`). Every total on screen comes from the server; **Complete sale** (Enter) prices everything again and, in one transaction, numbers the invoice (`INV-yyyy-######`), takes the stock, records the cost of each item and posts the payments. Cash over the total is change; anything unpaid becomes the customer's due within their credit limit (walk-ins pay in full). A discount above the cashier's limit needs a manager's login and password. A double click never sells twice. The register's expected cash now includes the cash taken.

| Selling | Size and colour | Payment |
|---|---|---|
| ![Point of sale](docs/screenshots/point-of-sale.png) | ![Size and colour picker](docs/screenshots/pos-size-colour.png) | ![Payment](docs/screenshots/pos-payment.png) |

| Sale complete | Dark mode |
|---|---|
| ![Sale complete](docs/screenshots/sale-complete.png) | ![Point of sale in dark mode](docs/screenshots/point-of-sale-dark.png) |

**Light and dark mode:** the sun/moon button in the top bar (every page, the till and the sign-in page follow it) switches the whole app; the choice is kept in that browser, and without one the device's setting decides. Printed documents are always black on white.

## Exchanges

**Sales → Exchange** swaps goods in one step: find the invoice, choose what comes back and what goes out (by SKU or barcode), check the totals, complete. The refund pays for the new items as exchange credit, so no cash goes in and out of the till; the customer pays any difference. Exchanges for something cheaper, or outside the return window, are taken as a normal return.

## Held sales

At the point of sale, **Hold** parks the cart (with an optional note) so the cashier can serve someone else; **On hold** lists their parked carts to resume or discard. Held carts keep nothing aside: resuming brings back today's prices and stock, and items no longer sold are left out with a message.

## Invoices

**Sales → Invoices** lists sales newest first, searchable by invoice number, customer name or mobile number, with date and status filters. Salespeople see their own sales; managers and admins see everyone's and who sold each one. Each invoice shows its items, discounts, payments, cash received and change, and prints as an **80 mm receipt** (the page is as long as the receipt, so roll printers don't feed blank paper) or an **A4 invoice**. After a sale, **Print receipt** on the sale-complete panel opens the receipt and the print dialog. The shop name, address, phone, BIN and a closing line on invoices come from settings (`Shop.Name`, `Shop.Address`, `Shop.Phone`, `Shop.VatRegistration`, `Sales.InvoiceFooter`; the settings page is SYS-03).

| Invoice history | Invoice |
|---|---|
| ![Invoices](docs/screenshots/invoices.png) | ![Invoice details](docs/screenshots/invoice-details.png) |

| 80 mm receipt | A4 invoice |
|---|---|
| ![Receipt](docs/screenshots/invoice-receipt.png) | ![A4 invoice](docs/screenshots/invoice-a4.png) |

## Cancelling a sale

A manager can cancel a sale from its invoice page (same day by default; once something has been returned, returns take over). The items go back into stock, and every payment is refunded by the method it came in: cash from the register that took the sale (or the manager's own register if that one has closed, never more than the drawer holds), card and mobile money as refund payments. The sale stays on record as **Cancelled** with the reason; nothing is deleted.

| Cancel | Cancelled |
|---|---|
| ![Cancel a sale](docs/screenshots/cancel-sale.png) | ![Cancelled sale](docs/screenshots/sale-cancelled.png) |

## Returns

**Sales → Returns**: type the invoice number, choose what comes back and in what condition, and say why. The refund is worked out from the invoice (each item's price after its share of discounts), never typed in. Resellable items go back into stock; damaged ones are held apart with a reason. The refund first clears anything still due on the sale, and the rest is paid back by cash (from your register) or the method you choose. Returns within the return window (7 days) and up to ৳3,000 complete straight away; others wait for a manager who didn't take them. Each return prints an 80 mm slip and shows on its invoice.

| Taking a return | Completed | Return slip |
|---|---|---|
| ![Return form](docs/screenshots/return-form.png) | ![Completed return](docs/screenshots/return-completed.png) | ![Return slip](docs/screenshots/return-slip.png) |

## Rejections

**Inventory → Rejections** lists goods held apart from stock — refused at receiving or brought back damaged — with where they came from (receipt and supplier, or return) and how many are still waiting. Each can be dealt with in parts: **written off** (inventory officers and managers, with a note), or **repaired and put back into stock** (managers only; a stock movement at the current average cost). Returning them to the supplier is done with a purchase return.

| Register | One rejection |
|---|---|
| ![Rejections](docs/screenshots/rejections.png) | ![Rejection](docs/screenshots/rejection-details.png) |

## Stock adjustments

**Inventory → Adjustments** corrects stock after a count, damage, loss or found goods. Inventory officers and managers request an adjustment with a reason and the items (scan or type the SKU or barcode, then −2 to take two out or 3 to add three). Someone other than the requester approves it, and only then does stock change, at each item's average cost. Damaged goods can be held in the rejections register instead of being written off.

| Request | Approved |
|---|---|
| ![Request adjustment](docs/screenshots/stock-adjustment-create.png) | ![Adjustment](docs/screenshots/stock-adjustment-details.png) |

## Stock transfers

**Inventory → Transfers** moves goods between warehouses, for example from the back store onto the shop floor. Inventory officers and managers list the items by SKU or barcode; the transfer posts immediately, taking stock out of one warehouse and into the other together, or not at all. A transfer made by mistake can be moved back once, which records a second transfer the other way.

![Stock transfer](docs/screenshots/stock-transfer-details.png)

## Manager dashboard

The manager's home page shows, for the last 7 days or any other dates:
- net revenue, gross profit and margin, and average sale;
- what customers owe and what the shop owes suppliers;
- a chart of revenue and gross profit by day;
- the approvals waiting (purchase orders, customer returns, stock adjustments, returns to suppliers);
- best sellers and money taken by payment method;
- the stock summary.

Every figure comes from the records; nothing is estimated. Chart.js 4.6 is served from `wwwroot/lib/chartjs` (MIT licence), not a CDN.

![Manager dashboard](docs/screenshots/manager-dashboard.png)

## Sales report

**Reports → Sales report** shows sales by day or by month for any dates, excluding VAT:
- sales, items, sales value, returns, net revenue and VAT;
- gross profit, for admins and managers;
- sales by category and money taken by payment method.

Salespeople see **My sales**: the same report for their own sales only, without profit.

![Sales report](docs/screenshots/sales-report.png)

## Profit and loss

**Reports → Profit and loss** (admins and managers) shows, for today, yesterday, the last 7 or 30 days, this or last month, or chosen dates, all excluding VAT:
- sales and returns, giving net revenue;
- cost of goods sold, at the average cost recorded on each sale;
- gross profit and margin;
- stock written off (adjustments and scrapped rejections);
- expenses by category;
- net profit;
- a day-by-day table.

## Purchase returns

From a goods receipt, **Return to supplier** sends goods back: either goods already in stock (found faulty later) or goods rejected at receiving. Inventory officers and managers request a return with a reason; a manager approves it. On approval, goods from stock leave stock and their cost is credited against what we owe the supplier; rejected goods leave the rejections register (they were never owed). Once handed over, the return is marked as sent with a courier or challan reference. **Purchasing → Purchase returns** lists them by status, and the supplier statement shows each credit.

| Request | Approved |
|---|---|
| ![Return to supplier](docs/screenshots/purchase-return-create.png) | ![Purchase return](docs/screenshots/purchase-return-details.png) |

## Customer dues

A customer's page shows what they owe, how much more they can buy on credit, their unpaid invoices and the payments received. **Collect payment** takes cash, card or mobile money against the oldest invoices first (or one invoice, from its invoice page), never more than is due; cash goes into the collector's open register. Each payment has a printable **money receipt**, and the **statement** lists sales, payments, cancellations and refunds with a running balance for any period. The customer list can show only customers who owe money.

| Account | Collect payment |
|---|---|
| ![Customer account](docs/screenshots/customer-account.png) | ![Collect payment](docs/screenshots/collect-due.png) |

| Statement | Money receipt |
|---|---|
| ![Statement](docs/screenshots/customer-statement.png) | ![Money receipt](docs/screenshots/money-receipt.png) |

## Supplier payables

A supplier's page (for managers and admins) shows what the shop owes them, their unpaid goods receipts and the payments made. **Pay supplier** pays the oldest receipts first (or one receipt, from the receipt's page), by bank transfer, cheque, mobile money or cash — cash from your open register if you have one, otherwise recorded as paid from the office. Each payment prints an A4 **payment voucher**, and the **statement** shows deliveries and payments with a running balance. The supplier list can show only suppliers the shop owes. Inventory officers see suppliers but not the money.

| Account | Pay supplier | Statement |
|---|---|---|
| ![Supplier account](docs/screenshots/supplier-account.png) | ![Pay supplier](docs/screenshots/pay-supplier.png) | ![Supplier statement](docs/screenshots/supplier-statement.png) |

## Reports, Excel and printing

Reports (`/Reports`): sales, profit and loss, purchasing, inventory and employee sales. Each one checks its own permission, and some columns (profit, money owed) only show for roles allowed to see them.
- **Print** prints the page on A4 without the app's menus, filters, tabs or buttons; wide tables tighten to fit the page instead of being cut off.
- **Download Excel** is for Admin, Manager and Inventory officer (`reports.export`). The file has one sheet per table. It holds the same figures and the same hidden columns as the page.

## Supplier account (portal)

Suppliers see **Account** in their portal:
- what the shop owes them, net of goods returned and payments made;
- every delivery received, with their invoice number, accepted value, returns, payments and what is still owed;
- each delivery's items, including refused quantities and why;
- payments made to them, with the receipts they settle;
- goods sent back to them once approved.

They only ever see their own records, and nothing internal.

![Supplier account](docs/screenshots/supplier-account.png)

## Expenses

**Finance → Expenses** records what the shop spends (rent, bills, wages, tea…) by category, with how it was paid. A manager with a register open can take the cash from that drawer, which lowers the cash expected when it is closed. Expenses are never changed or deleted: a mistake is voided with a reason. The list filters by dates, category and status and shows the posted total. Managers keep the categories under **Finance → Expense categories**; admins can read expenses.

| Expenses | Record |
|---|---|
| ![Expenses](docs/screenshots/expenses.png) | ![Record expense](docs/screenshots/expense-create.png) |

## Customers

Registered customers live under **People → Customers** (walk-in sales need none). Each gets a fixed code (`CUS-0001` …). A mobile number belongs to one current customer, compared by its digits, so "01712-345678", "01712 345678" and "+880 1712-345678" are the same number — the database enforces it too, and the counter can find a customer by phone however it is typed (`/People/Customers/lookup`, used by the POS screen). Salespeople can add and edit customers; only managers and admins can set a **credit limit** (0 = must pay in full), and the server refuses a limit change from anyone else even if the form is tampered with.

![Customers](docs/screenshots/customers.png)

## Cash registers

Before selling, a salesperson opens a register (**Sales → Cash register**): they pick a free till (Counter 1, Counter 2) and count the opening float. Each register and each employee can have only one open session; the database enforces it even when two tills race. At the end of the shift they count the drawer and close it: the difference from the expected cash is recorded, and managers are notified when it's over the threshold (৳100 unless set otherwise). Managers see every session under **Sales → Register sessions** and can close one that was left open, with a reason. Payment methods (Cash, Card, bKash, Nagad, Bank transfer) and two registers are created in every new database.

Expected cash is the opening float for now; cash sales, refunds and cash expenses are added when checkout and payments exist (POS-04, FIN-01).

| Opening a register | Register sessions |
|---|---|
| ![Open a register](docs/screenshots/cash-register-open.png) | ![Register sessions](docs/screenshots/register-sessions.png) |

## Goods receiving

When a delivery arrives, an inventory officer or manager opens the purchase order and chooses **Receive goods**. For each item they count what is **accepted** and what is **rejected** (with a reason such as *Damaged* or *Wrong size*), add the supplier's invoice or challan number, and post. Posting is one transaction:

- accepted goods go into the order's warehouse as `GoodsReceipt` stock movements at the order's cost, and the item's weighted average cost is updated;
- rejected goods are recorded separately (`Rejections`) and never become stock; managers are notified;
- the order moves to **Partly received** or **Received**, and the receipt (`GRN-yyyy-######`) records the amount owed for the accepted goods.

Over-delivery, a rejection without a reason, a repeated invoice number, or an order someone else just changed are refused, and nothing is saved. Receipts are listed under **Purchasing → Goods receipts** and on each order.

| Receiving a delivery | The posted receipt |
|---|---|
| ![Receive goods](docs/screenshots/goods-receiving.png) | ![Goods receipt](docs/screenshots/goods-receipt.png) |

## Supplier portal

Supplier logins see their own company, open orders (awaiting confirmation, open, units to deliver, value) and **Purchase orders**: every order of *their* supplier from the moment it was approved, with items, barcodes, agreed prices, delivery warehouse and dates, and what has been delivered. Drafts, orders awaiting approval, rejected orders, other suppliers' orders, internal notes, approver names and average costs are never shown; any other id is "not found". Notifications about their orders open the portal page.

A newly approved order asks **"Can you deliver this order?"**: the supplier confirms it or declines it with a reason. The answer is checked on the server (own supplier, still waiting for an answer, latest version), stored with who answered and when, shown in the staff order's history, and sent once to the order's creator, managers and inventory officers. A declined order shows the reason to staff, who can cancel it. Shipment details come once shipments exist (PUR-03).

| Supplier dashboard | Answering an order | What staff see after a decline |
|---|---|---|
| ![Supplier dashboard](docs/screenshots/supplier-dashboard.png) | ![Confirm or decline](docs/screenshots/supplier-confirm-order.png) | ![Declined order](docs/screenshots/purchase-order-declined.png) |

## Notifications

The bell in the top bar shows each user's unread count (refreshed every minute) and their latest messages; opening one marks it read and goes to the record it's about. **Notifications** lists them all with an Unread tab, "Mark as read" and "Mark all as read". Each person sees only their own messages, and only links inside the app are ever followed. Administrators are told once when an account gets locked by repeated wrong passwords.

![Notification bell](docs/screenshots/notifications.png)

## Suppliers

People → Suppliers lists the companies you buy from, with contact details, payment terms and their supplier-portal logins. Admins and managers add and edit suppliers (codes like `SUP-0003` are assigned automatically and never reused); inventory officers can look them up. Deactivating a supplier stops new purchase orders and locks out all of its portal logins at once; a supplier with logins or history can't be removed, only deactivated.

![Supplier details](docs/screenshots/supplier-details.png)

Front-end assets are self-hosted (Bootstrap 5.3.9, Inter, a Lucide icon sprite built by `tools/build-icon-sprite.py`); there are no CDN dependencies.

## Repository layout

| Path | Contents |
|---|---|
| `src/GarmentsPOS.Domain` | Entities, enums, business rules (no dependencies) |
| `src/GarmentsPOS.Application` | Feature services, DTOs, interfaces |
| `src/GarmentsPOS.Infrastructure` | EF Core, Identity, seeding, numbering, exports |
| `src/GarmentsPOS.Web` | MVC host, role areas, views, static assets |
| `tests/` | Unit and integration tests |
| `docs/` | Architecture, database design, workflows, permissions, roadmap |

## Documentation

- [Project architecture](docs/PROJECT_ARCHITECTURE.md)
- [Database design](docs/DATABASE_DESIGN.md)
- [Business workflows](docs/BUSINESS_WORKFLOWS.md)
- [Roles and permissions](docs/ROLE_PERMISSIONS.md)
- [Development roadmap](docs/DEVELOPMENT_ROADMAP.md)
