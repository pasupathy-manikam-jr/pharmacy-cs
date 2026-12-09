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
- [x] Goods receipts, stock adjustments and branch transfers: ledger side (`ReceiveGoods`, `AdjustStock`,
      `TransferStock`); their pages are still to do (below)
- [x] Dashboard, POS, shifts (open, close, cash summary), sales list and receipt, customers (list, create, edit,
      account payments, balance)
- [x] Seeder: branch, the four demo logins, suppliers, 22 products with two batches each, customers, a closed
      shift of demo trading with a refund, a draft purchase order (`DatabaseSeeder`)

## To do, in order

- [ ] Stock pages: index, movements, adjust, transfer (`StockController`)
- [ ] Products (+ image upload) and CSV import (`ProductController`, `ProductImportController`)
- [ ] Suppliers, goods receipts, purchase orders (`SupplierController`, `GoodsReceiptController`,
      `PurchaseOrderController`)
- [ ] Prescriptions, poison registers (`PrescriptionController`, `RegisterController`)
- [ ] Reports + CSV (`ReportController`)
- [ ] Users, branches (+ switch), audit log (`UserController`, `BranchController`, `AuditLogController`)
- [ ] Settings: profile, password, appearance (`Settings/*`)
- [ ] Daily stock digest mail at 07:47 (`pharmacy:stock-digest`)
- [ ] MyInvois e-invoicing (the parts of `e-invoice-sdk` pharmacy calls): summary on receipts is done; documents,
      submit/poll/cancel, consolidation and settings pages are not. Keep it disabled on staging; "tested" at most.
- [ ] `DemoHistorySeeder` (30 days of backdated trading, a second branch, packshots)

## Not ported (decided)

- Two-factor authentication, passkeys, password reset, email verification: the login page's passkey button and
  the security page's two-factor section have no backend here.
- Password rule: min 8 (min 12 + mixed case, numbers, symbols in Production), without the "uncompromised"
  (HaveIBeenPwned) check.

## Staging

- Blocked (2026-12-09): Apache on the staging box answers 403 to `.htaccess` `[P]` proxy rules (static files in
  the same dir are served), so `/pharmacy-cs` can't reach the app on 127.0.0.1:8203. The root-side fix is in
  `deploy/apache-proxy.conf`. User linger is off, so the app would run from cron (`deploy/run.sh`), not systemd.
