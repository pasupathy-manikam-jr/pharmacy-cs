using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;

namespace Pharmacy.Tests;

/// The core flow through HTTP, middleware and all: sign in, open a shift, sell, see the receipt, refund.
public sealed class HttpFlowTests
{
    [Fact]
    public async Task Seeded_demo_login_reaches_the_dashboard()
    {
        using var app = new TestApp();
        await app.Run(s => Seeder.Run(s));
        var browser = await app.Browser();

        await browser.SignIn("pharmacist@pharmacy.test", "Zx123456");
        var page = await browser.Page("/dashboard");

        Assert.Equal("Dashboard", page.GetProperty("component").GetString());
        var auth = page.GetProperty("props").GetProperty("auth");
        Assert.Equal("Lim Wei Ling", auth.GetProperty("user").GetProperty("name").GetString());
        Assert.Contains("pharmacist", auth.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.True(page.GetProperty("props").GetProperty("stats").GetProperty("sales_count").GetInt32() >= 5);
    }

    [Fact]
    public async Task Demo_history_seeds_a_month_of_trading_and_a_second_branch()
    {
        using var app = new TestApp();
        await app.Run(s => Seeder.Run(s, history: true));

        Assert.True(app.Query(db => db.Sales.Count()) > 60);
        Assert.True(app.Query(db => db.Refunds.Count()) >= 1);
        Assert.Equal(5, app.Query(db => db.PurchaseOrders.Count()));
        var bangsar = app.Query(db => db.Branches.Single(b => b.Name.EndsWith("Bangsar")).Id);
        // A product sold out over the month is left out of the transfer, as in PHP.
        Assert.InRange(app.Query(db => db.StockLevels.Count(l => l.BranchId == bangsar && l.Qty == 10)), 1, 5);
        Assert.All(app.Query(db => db.StockLevels.Select(l => l.Qty).ToList()), qty => Assert.True(qty >= 0));
        Assert.True(File.Exists(Path.Combine(app.Storage, "public/products/demo-1.svg")));
    }

    [Fact]
    public async Task Wrong_password_goes_back_with_an_error()
    {
        using var app = new TestApp();
        var staff = app.Staff(app.Branch(), Roles.Cashier);
        var browser = await app.Browser();

        var response = await browser.Post("/login", new { email = staff.Email, password = "nope" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var errors = (await (await browser.Get("/login", inertia: true)).Content.ReadAsStringAsync());
        Assert.Contains("These credentials do not match our records.", errors);
    }

    [Fact]
    public async Task Guests_are_sent_to_login()
    {
        using var app = new TestApp();
        var browser = await app.Browser();

        var response = await browser.Get("/pos");

        Assert.Equal("/login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_without_csrf_token_is_419()
    {
        using var app = new TestApp();
        var client = app.CreateClient();

        var response = await client.PostAsync("/login", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal((HttpStatusCode)419, response.StatusCode);
    }

    [Fact]
    public async Task Pos_sale_over_http_then_receipt_and_refund()
    {
        using var app = new TestApp();
        await app.Run(s => Seeder.Run(s));
        var pharmacist = app.Query(db => db.Users.Single(u => u.Email == "pharmacist@pharmacy.test"));
        var browser = await app.Browser();
        await browser.SignIn(pharmacist.Email, "Zx123456");

        var pos = await browser.Page("/pos");
        Assert.Equal(JsonValueKind.Null, pos.GetProperty("props").GetProperty("shift").ValueKind);
        var panadol = pos.GetProperty("props").GetProperty("products").EnumerateArray().First(p => p.GetProperty("name").GetString() == "Panadol");
        Assert.True(panadol.GetProperty("on_hand").GetInt32() > 0);

        await browser.Post("/shifts", new { opening_float_sen = 10000 });
        var response = await browser.Post("/pos", new
        {
            customer_id = (long?)null,
            lines = new[] { new { product_id = panadol.GetProperty("id").GetInt64(), qty = 10, dosage = (string?)null } },
            discount_sen = 0,
            payment_method = "cash",
            tendered_sen = 500,
        });
        var location = response.Headers.Location?.OriginalString;
        Assert.StartsWith("/sales/", location);

        var receipt = await browser.Page(location!);
        Assert.Equal("sales/Show", receipt.GetProperty("component").GetString());
        var sale = receipt.GetProperty("props").GetProperty("sale");
        Assert.Equal(300, sale.GetProperty("total_sen").GetInt64());
        var line = sale.GetProperty("lines")[0];
        Assert.Equal("Panadol", line.GetProperty("product").GetProperty("name").GetString());

        var refund = await browser.Post($"{location}/refund", new { reason = "Changed mind", lines = new Dictionary<string, int> { [line.GetProperty("id").GetInt64().ToString()] = 4 } });
        Assert.Equal(location, refund.Headers.Location?.OriginalString);
        var after = await browser.Page(location!);
        Assert.Equal(4, after.GetProperty("props").GetProperty("sale").GetProperty("lines")[0].GetProperty("refunded_qty").GetInt32());
    }

    [Fact]
    public async Task Cashier_cannot_refund_and_validation_errors_come_back_on_the_field()
    {
        using var app = new TestApp();
        var cashier = app.Staff(app.Branch(), Roles.Cashier);
        var browser = await app.SignedIn(cashier);

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.Post("/sales/1/refund", new { reason = "x", lines = new { } })).StatusCode);

        await browser.Post("/pos", new { lines = Array.Empty<object>(), payment_method = "cash" });
        var errors = await browser.Errors();
        Assert.Equal("The lines field is required.", errors.GetProperty("lines").GetString());
    }
}
