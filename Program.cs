using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Pharmacy;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.EInvoice;
using Pharmacy.Http;
using Pharmacy.Pages;
using Pharmacy.Stock;

var builder = WebApplication.CreateBuilder(args);
// Local secrets (DB password) for development, never committed; servers set environment variables.
if (builder.Environment.IsDevelopment())
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
var config = builder.Configuration;

// Served under a subfolder on staging (/pharmacy-cs behind Apache): every URL, redirect and cookie carries it.
Paths.Base = (config["App:PathBase"] ?? "").TrimEnd('/');
var cookiePath = Paths.Base == "" ? "/" : Paths.Base;

builder.Services.AddDbContext<AppDb>(options =>
{
    var connection = config.GetConnectionString("Default")
        ?? throw new InvalidOperationException("ConnectionStrings:Default is not set.");
    _ = config["Database:Driver"] switch
    {
        "mysql" => options.UseMySQL(connection),
        "sqlite" => options.UseSqlite(connection),
        var driver => throw new InvalidOperationException($"Unsupported Database:Driver '{driver}'."),
    };
});

builder.Services.AddDistributedMemoryCache();
builder.Services.AddDataProtection()
    .SetApplicationName("pharmacy-cs")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "storage/keys")));
builder.Services.AddSession(options =>
{
    options.Cookie.Name = "pharmacy_cs_session";
    options.Cookie.Path = cookiePath;
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.IdleTimeout = TimeSpan.FromMinutes(config.GetValue("Session:LifetimeMinutes", 120));
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "pharmacy_cs_auth";
        options.Cookie.Path = cookiePath;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            // Laravel's `redirect()->intended()`: back to the page that asked for a login.
            if (HttpMethods.IsGet(context.Request.Method))
                context.HttpContext.Session.SetString(Session.IntendedKey, $"{context.Request.Path}{context.Request.QueryString}");
            context.Response.Redirect(Paths.Url("/login"));
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
// Inertia's client sends the XSRF-TOKEN cookie back as this header, as Laravel's does.
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "pharmacy_cs_antiforgery";
    options.Cookie.Path = cookiePath;
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

// Laravel's `throttle:6,1` on the password change: six requests a minute per signed-in user.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("password", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Clock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Audit>();
builder.Services.AddScoped<Ledger>();
builder.Services.AddHostedService<StockDigestSchedule>();
builder.Services.AddEInvoicing();

var app = builder.Build();

// `dotnet Pharmacy.dll migrate` / `db:seed`: run by the deploy script, then exit.
if (args.Contains("migrate") || args.Contains("db:seed"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    if (args.Contains("migrate")) await db.Database.MigrateAsync();
    if (args.Contains("db:seed")) await Seeder.Run(scope.ServiceProvider, history: true);
    return;
}

// `dotnet Pharmacy.dll pharmacy:stock-digest`: the daily digest on demand (the schedule runs it at 07:47).
if (args.Contains("pharmacy:stock-digest"))
{
    using (var scope = app.Services.CreateScope())
        Console.WriteLine($"Stock digest: {(await StockDigest.Run(scope.ServiceProvider)).Count} mail(s) sent.");
    await app.DisposeAsync(); // flushes the console log (the "log" mailer writes there)
    return;
}

Vite.PublicPath = Path.Combine(app.Environment.ContentRootPath, "public");
var storage = app.Configuration["Storage:App"] ?? Path.Combine(app.Environment.ContentRootPath, "storage/app");
var publicDisk = Path.Combine(storage, "public");
Directory.CreateDirectory(publicDisk);

app.UseForwardedHeaders();
if (Paths.Base != "") app.UsePathBase(Paths.Base);
app.Use(Paths.Middleware);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Vite.PublicPath),
});
// Laravel's `storage:link`: the public disk at /storage.
app.UseStaticFiles(new StaticFileOptions
{
    RequestPath = "/storage",
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(publicDisk),
});
app.Use(MethodOverride.Middleware);
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseRateLimiter();
app.Use(CurrentUserExtensions.LoadUser);
app.UseAuthorization();
app.Use(Inertia.Middleware);
app.Use(Validation.Middleware);
app.Use(async (context, next) =>
{
    // Laravel's VerifyCsrfToken: a readable XSRF-TOKEN cookie, checked on every state-changing request.
    var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
    if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
        && !await antiforgery.IsRequestValidAsync(context))
    {
        context.Response.StatusCode = 419;
        return;
    }
    context.Response.OnStarting(() =>
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions { HttpOnly = false, SameSite = SameSiteMode.Lax, Path = cookiePath });
        return Task.CompletedTask;
    });
    await next(context);
});

app.MapGet("/up", () => Results.Ok());
app.MapGet("/", (HttpContext context) => Inertia.Render("Welcome"));
app.MapPost("/locale", LocaleSwitch.Update);

var guest = app.MapGroup("").AddEndpointFilter(async (context, next) =>
    context.HttpContext.CurrentUser() is null ? await next(context) : Results.Redirect("/dashboard"));
guest.MapGet("/login", Session.Create);
guest.MapPost("/login", Session.Store);

var staff = app.MapGroup("").RequireAuthorization();
staff.MapPost("/logout", (Delegate)Session.Destroy);
staff.MapGet("/user/confirm-password", Session.ConfirmCreate);
staff.MapPost("/user/confirm-password", Session.ConfirmStore);

staff.MapGet("/dashboard", Dashboard.Show);
staff.MapGet("/pos", Pos.Index);
staff.MapPost("/pos", Pos.Store);
staff.MapGet("/shifts", Shifts.Index);
staff.MapPost("/shifts", Shifts.Store);
staff.MapPost("/shifts/close", Shifts.Close);
staff.MapGet("/sales", Sales.Index);
staff.MapGet("/sales/{id:long}", Sales.Show);
staff.MapGet("/customers", Customers.Index);
staff.MapPost("/customers", Customers.Store);
staff.MapGet("/customers/{id:long}", Customers.Show);
staff.MapPut("/customers/{id:long}", Customers.Update);
staff.MapPost("/customers/{id:long}/payments", Customers.Payment);

var pharmacist = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist);
pharmacist.MapPost("/sales/{id:long}/refund", Sales.Refund);
Stock.Map(staff);
Suppliers.Map(staff);
Receipts.Map(staff);
PurchaseOrders.Map(staff);
Products.Map(staff);
ProductImport.Map(staff);
Prescriptions.Map(staff);
Register.Map(staff);
AuditLogs.Map(staff);
Users.Map(staff);
Branches.Map(staff);
Settings.Map(staff);
Settings.MapPasskeys(app);
Reports.Map(staff);
EInvoices.Map(staff);

app.Run();

public partial class Program;
