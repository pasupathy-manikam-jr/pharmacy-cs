# pharmacy-cs

A C# / ASP.NET Core 10 port of [pharmacy](https://github.com/pasupathy-manikam-jr/pharmacy), a Malaysian community
pharmacy system originally written in Laravel 13 + Inertia 3 + Vue 3: point of sale with first-expiry-first-out
(FEFO) batch stock, the Poisons Act registers, purchasing, shifts, customer accounts, reports and MyInvois
e-invoicing.

Only the backend is rewritten. The Vue 3 + TypeScript + Tailwind pages are the original app's, unchanged, served
through a small Inertia v3 adapter. Progress is tracked in [PORTING.md](PORTING.md); conventions are in
[AGENTS.md](AGENTS.md).

## Run locally

Needs the .NET 10 SDK, Node 24 and MySQL.

```sh
npm ci
# create appsettings.Local.json with ConnectionStrings:Default for your MySQL and "App": {"DemoLogins": true}
dotnet run -- migrate db:seed         # schema (EF Core migrations) + demo data
npm run dev                           # Kestrel + Vite
```

Demo logins (password `Zx123456`): `owner@pharmacy.test`, `pharmacist@pharmacy.test`,
`assistant@pharmacy.test`, `cashier@pharmacy.test`.

## Test

```sh
dotnet test --solution pharmacy-cs.slnx
npm run types:check && npm run check && npm run build
```

## Deploy (staging)

GitHub Actions builds everything (`release.yml`: assets with `APP_PATH_PREFIX=pharmacy-cs`, a self-contained
linux-x64 app); nothing is built on the server. From a checkout:

```sh
scripts/deploy.sh            # latest main: fetch artifact → releases/<sha> → migrate → current → restart
scripts/deploy.sh <old-sha>  # rollback (migrations only go forward)
scripts/smoke.sh https://ui.staging.oriclabdev.com/pharmacy-cs   # curl login check
```

The server needs `~/pharmacy-cs/.env` (`ConnectionStrings__Default`, `App__PathBase=/pharmacy-cs`,
`ASPNETCORE_URLS=http://127.0.0.1:8203`). The app is kept running by cron (`deploy/run.sh`, @reboot plus a
minute watchdog) because user linger is off. Staging is currently blocked on the Apache proxy: see PORTING.md.
