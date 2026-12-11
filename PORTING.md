# Porting pharmacy → pharmacy-cs

Each module is ported from the PHP app (paths relative to its `app/`), with tests. The Vue pages are unchanged.

## Done

- [x] Foundation: Inertia adapter, Vite (with the `/pharmacy-cs` subfolder), shared props, Laravel-style
      validation messages in en/ms/zh, paginator/sort, `_method` override, locale switch (`LocaleController`)
- [x] Schema: every table of the 10 PHP migrations, as EF Core entities and one `Initial` migration (MySQL checked
      locally: migrate + seed)
- [x] Login, logout, password confirmation, login rate limit, demo logins (`Fortify`, `DatabaseSeeder::LOGINS`)
- [x] Stock ledger and FEFO allocation, test-first (`Actions/Pharmacy/StockLedger`, `AllocateStock`)
- [x] POS sale with the Poisons Act register, test-first (`CompleteSale`, `PosController`)
- [x] Refunds with register reversals (`RefundSale`, `SaleController`)
- [x] Dashboard, POS, shifts (open, close, cash summary), sales list and receipt, customers (list, create, edit,
      account payments, balance)
- [x] Stock pages: index, movements, adjust, transfer; suppliers; goods receipts; purchase orders with status
      changes (`StockController`, `SupplierController`, `GoodsReceiptController`, `PurchaseOrderController`). A receipt
      can only close a purchase order of the user's own branch (PHP accepted any order id).
- [x] Products with image upload (jpg/png/webp, 2 MB, checked by content) and CSV import + template
      (`ProductController`, `ProductImportController`). The whole form, image included, is validated before saving.
- [x] Prescriptions, the four Poisons Act registers with date filters, audit log (`PrescriptionController`,
      `RegisterController`, `AuditLogController`)
- [x] Reports: daily takings, sales by product, by staff, payment methods, stock valuation, write-offs, each with
      CSV (`ReportController`)
- [x] Users, branches (+ switch), settings: profile, password, appearance, security page behind password
      confirmation (`UserController`, `BranchController`, `Settings/*`)
- [x] Daily stock digest mail at 07:47 MYT (`pharmacy:stock-digest`; `dotnet Pharmacy.dll pharmacy:stock-digest`
      runs it now). Mail: `Mail:Mailer` = log or smtp; SMTP sending not tried against a real server.
- [~] MyInvois e-invoicing (the parts of `e-invoice-sdk` pharmacy calls): submit/poll/cancel for sales and refund
      notes, monthly consolidation, settings. Drivers: `disabled` (default, staging), `fake` (tests), `myinvois`
      (HTTP client for unsigned v1.0 documents). **Tested only**: the real driver has never talked to LHDN. Not
      ported: XAdES signing (so production, which requires signed documents, cannot submit), the local Jiannius
      validator. Credentials are encrypted with ASP.NET Data Protection, so rows saved by the PHP app must be
      re-entered. Line amounts follow the SDK's documented meaning (the PHP builder subtracted discounts twice).
- [x] Seeder: branch, the four demo logins, suppliers, 22 products with two batches each, customers, a closed
      shift of demo trading with a refund, a draft purchase order (`DatabaseSeeder`)

- [x] `DemoHistorySeeder` as `Database/DemoHistory.cs` (30 days of backdated trading, a second branch with a
      transfer, packshot images), run by `db:seed` after a fresh seed; tests skip it as PHP's do. Not ported: its
      sandbox e-invoices (PHP adds them only under the fake driver).
- [x] The 6-a-minute limit on password changes (`throttle:6,1`), ASP.NET's rate limiter
- [x] Malay and Chinese text for the strings new to this port

## Not ported (decided)

- Two-factor authentication, passkeys, password reset, email verification. The passkey endpoints answer 422
  "Passkeys are not available." so the login page shows an error instead of breaking.
- Password rule: min 8 (min 12 + mixed case, numbers, symbols in Production), without the "uncompromised"
  (HaveIBeenPwned) check.

## Staging

- Blocked (2026-12-09): Apache on the staging box answers 403 to `.htaccess` `[P]` proxy rules (static files in
  the same dir are served), so `/pharmacy-cs` can't reach the app on 127.0.0.1:8203. The root-side fix is in
  `deploy/apache-proxy.conf`. User linger is off, so the app would run from cron (`deploy/run.sh`), not systemd.
