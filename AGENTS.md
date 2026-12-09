# pharmacy in C# (ASP.NET Core)

A port of pharmacy (Laravel 13 + Inertia 3 + Vue 3, GitHub `pasupathy-manikam-jr/pharmacy`) to ASP.NET Core 10.
There is no Laravel for C#: this is plain ASP.NET Core minimal APIs with a small in-house Inertia v3 adapter
(copied from `~/Sites/cp4-cs`), serving the original app's Vue pages unchanged (`resources/js`).

## Project Layout

- `Program.cs` — services (EF Core, session, cookie auth, antiforgery), middleware, routes, `migrate`/`db:seed`.
- `Http/` — Inertia protocol, Vite tags, shared props, Laravel-style form reading and validation (`Rules`, with
  Laravel's messages from `lang/laravel/*.json`), paginator and sort, `_method` override, the `/pharmacy-cs` prefix.
- `Database/` — `Entities.cs` (one class per table), `AppDb.cs` (mappings, append-only guard, timestamps),
  `Migrations/` (EF Core, this app owns its schema), `Seeder.cs` (demo logins and catalogue).
- `Pharmacy/Ledger.cs` — the correctness-critical core: stock moves, FEFO allocation, sales with the Poisons Act
  register, refunds, goods receipts, adjustments, transfers (PHP `app/Actions/Pharmacy` + `StockLedger`).
- `Pages/` — page handlers, one static class per PHP controller (`Pos`, `Sales`, `Shifts`, `Customers`, ...).
- `Auth/` — login, logout, password confirmation, current user, role filter (spatie's `role:` middleware).
- `resources/js/{actions,routes,wayfinder}` — Wayfinder route files generated once from the PHP app
  (`php artisan wayfinder:generate --with-form`) and committed; regenerate there if routes change.
- `tests/Pharmacy.Tests/` — xUnit v3 tests on in-memory SQLite.

## Rules

- Port behavior from the PHP source (clone it outside this repo) and keep prop shapes identical: the Vue pages are
  not edited. JSON names are snake_case (`Http/Json.cs`); dates go out as Laravel does.
- Stock only moves through `Ledger.Move` (atomic `qty + delta >= 0` update). `StockMovement`, `PoisonRegisterEntry`
  and `AuditLog` rows are append-only (`AppDb` throws on update/delete). Sales and refunds run in one transaction.
- Every page is scoped to the signed-in user's branch (`user.BranchId()`); another branch's record is a 404.
- Strings shown to users go through `context.T("English text")` (keys of `lang/{ms,zh}.json`).
- Morph type columns keep PHP class names (`App\Models\Sale`) so the data reads the same as the PHP app's.

## Commands

- .NET SDK: `export PATH=$HOME/.dotnet:$PATH`.
- Run: `npm run dev` (Kestrel + Vite), or `dotnet run`. DB: `dotnet run -- migrate db:seed`.
- Test: `dotnet test --solution pharmacy-cs.slnx` (filter: `-- --filter-method "*Fefo*"`).
- Format C#: `dotnet format pharmacy-cs.slnx`; CI runs `--verify-no-changes`. Warnings are errors.
- Frontend: `npm run types:check`, `npm run check` / `npm run check:fix`, `npm run build`.
- Migrations: `dotnet ef migrations add <Name> -o Database/Migrations` (local tool, `dotnet tool restore`). Run it
  with no `.claude/worktrees/` checkouts present: EF finds the model snapshot by searching the folder tree.
- Before pushing, run everything `.github/workflows/ci.yml` runs.

## Database

- MySQL in production (Oracle's `MySql.EntityFrameworkCore`), SQLite in tests. Every query is LINQ.
- Oracle's provider can't read `date` columns as `DateOnly`; `AppDb.ConfigureConventions` maps them through
  DateTime. SQLite tests don't prove MySQL translation: run `migrate db:seed` against local MAMP after model changes.
- Timestamps are stored as local Asia/Kuala_Lumpur wall-clock time (`Clock`), as Laravel stores them.

## Configuration

`appsettings.json` holds non-secret defaults. Secrets come from `appsettings.Local.json` (Development only,
gitignored) or, on servers, environment variables (`ConnectionStrings__Default`, `App__PathBase=/pharmacy-cs`,
`App__DemoLogins`). Data-protection keys live in `storage/keys`.
