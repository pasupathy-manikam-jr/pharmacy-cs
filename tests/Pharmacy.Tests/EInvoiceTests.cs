using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;
using Pharmacy.EInvoice;
using Pharmacy.Stock;

namespace Pharmacy.Tests;

/// E-invoicing on the fake driver (submit, poll, cancel, consolidate), the disabled default, the document builder,
/// and the MyInvois client's requests against a fake HTTP handler. Nothing here reaches LHDN.
public sealed class EInvoiceTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;
    readonly User owner;

    public EInvoiceTests()
    {
        branch = app.Branch(tin: "C1234567890");
        owner = app.Staff(branch, Roles.Owner);
        app.Seed(new Shift { BranchId = branch.Id, UserId = owner.Id, OpeningFloatSen = 0, OpenedAt = DateTime.Now },
            new EInvoiceSetting { Tin = "C1234567890", Environment = "sandbox", Active = true, Unsigned = true, ClientId = "id", ClientSecret = "secret" });
    }

    public void Dispose() => app.Dispose();

    FakeDriver Fake => app.Services.GetRequiredService<FakeDriver>();

    async Task<Product> Stocked(int priceSen = 1000, int taxRateBp = 0)
    {
        var p = new Product { Name = "P" + Guid.NewGuid().ToString("N")[..8], PriceSen = priceSen, TaxRateBp = taxRateBp };
        var supplier = new Supplier { Name = "S" };
        app.Seed(p, supplier);
        await app.Run(s => s.GetRequiredService<Ledger>().Receive(owner.Id, new ReceiptInput(supplier.Id, null, null, PharmacyFlowTests.Today, "paid",
            [new ReceiptLineInput(p.Id, "B" + p.Id, PharmacyFlowTests.Today.AddYears(1), 100, 100)])));
        return p;
    }

    Task<Sale> Sell(SaleInput input) => app.Run(s => s.GetRequiredService<Ledger>().Sell(owner.Id, input with { PaymentMethod = input.PaymentMethod == "cash" ? "card" : input.PaymentMethod }));

    static string? Toast(JsonElement page) =>
        page.TryGetProperty("flash", out var flash) ? flash.GetProperty("toast").GetProperty("message").GetString() : null;

    EInvoiceDocument Doc() => app.Query(db => db.EInvoiceDocuments.AsNoTracking().Single());

    [Fact]
    public async Task Sale_with_customer_tin_is_submitted_polled_to_valid_and_cancelled_inside_72_hours()
    {
        var customer = new Customer { Name = "Acme Sdn Bhd", Tin = "C9999999999", Brn = "202001000001" };
        app.Seed(customer);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new((await Stocked()).Id, 2)], PaymentMethod = "card" });
        var browser = await app.SignedIn(owner);

        await browser.Post($"/einvoice/sales/{sale.Id}", new { });
        Assert.Equal("Sent to LHDN. Use “Check status” if it still shows submitted.", Toast(await browser.Page($"/sales/{sale.Id}")));
        var doc = Doc();
        Assert.Equal((Status.Submitted, "01", sale.Number, Sale.MorphType), (doc.Status, doc.Type, doc.Number, doc.EinvoiceableType));
        Assert.StartsWith("UUID-", doc.Uuid);
        Assert.Equal("C9999999999", Assert.Single(Fake.Submitted).Buyer.Tin);

        await browser.Post($"/einvoice/{doc.Id}/poll", new { });
        var page = await browser.Page($"/sales/{sale.Id}");
        var einvoice = page.GetProperty("props").GetProperty("einvoice");
        Assert.Equal("valid", einvoice.GetProperty("status").GetString());
        Assert.True(einvoice.GetProperty("can_cancel").GetBoolean());
        Assert.Contains($"/{doc.Uuid}/share/LONG-{doc.Uuid}", einvoice.GetProperty("validation_url").GetString());

        // Resubmitting a valid document is refused.
        await browser.Post($"/einvoice/sales/{sale.Id}", new { });
        Assert.Equal($"E-invoice {sale.Number} is already valid.", Toast(await browser.Page("/einvoice")));

        await browser.Post($"/einvoice/{doc.Id}/cancel", new { reason = "Wrong buyer" });
        Assert.Equal("Cancellation sent to LHDN.", Toast(await browser.Page("/einvoice")));
        Assert.Equal((Status.Cancelled, "Wrong buyer"), (Doc().Status, Doc().CancelReason));
        Assert.Equal(doc.Uuid, Assert.Single(Fake.Cancelled));
        Assert.Equal(new[] { "submit", "poll", "cancel" }, app.Query(db => db.EInvoiceLogs.OrderBy(l => l.Id).Select(l => l.Action).ToList()));
        Assert.True(app.Query(db => db.AuditLogs.Any(a => a.Action == "einvoice.cancelled")));
    }

    [Fact]
    public async Task Cancel_after_72_hours_is_refused()
    {
        var customer = new Customer { Name = "Acme", Tin = "C9999999999" };
        app.Seed(customer);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new((await Stocked()).Id, 1)] });
        var browser = await app.SignedIn(owner);
        await browser.Post($"/einvoice/sales/{sale.Id}", new { });
        await browser.Post($"/einvoice/{Doc().Id}/poll", new { });
        await app.Run(s => s.GetRequiredService<AppDb>().EInvoiceDocuments
            .ExecuteUpdateAsync(d => d.SetProperty(x => x.ValidatedAt, DateTime.Now.AddHours(-73))));

        await browser.Post($"/einvoice/{Doc().Id}/cancel", new { reason = "Late" });

        Assert.Equal("The 72-hour cancellation window has passed. Issue a credit note instead.", Toast(await browser.Page("/einvoice")));
        Assert.Equal(Status.Valid, Doc().Status);
        Assert.Empty(Fake.Cancelled);
    }

    [Fact]
    public async Task Walk_in_sale_cannot_get_its_own_einvoice_and_pharmacist_cannot_open_the_index()
    {
        var sale = await Sell(new SaleInput { Lines = [new((await Stocked()).Id, 1)] });
        var pharmacist = app.Staff(branch, Roles.Pharmacist);
        var browser = await app.SignedIn(pharmacist);

        await browser.Post($"/einvoice/sales/{sale.Id}", new { });

        Assert.StartsWith("This customer has no TIN.", Toast(await browser.Page("/dashboard")));
        Assert.Equal(0, app.Query(db => db.EInvoiceDocuments.Count()));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.Get("/einvoice", inertia: true)).StatusCode);
    }

    [Fact]
    public async Task Consolidates_a_month_of_walk_in_sales_net_of_refunds()
    {
        var p = await Stocked(1000);
        var a = await Sell(new SaleInput { Lines = [new(p.Id, 2)] }); // 2000
        var b = await Sell(new SaleInput { Lines = [new(p.Id, 1)] }); // 1000, refunded in full
        var c = await Sell(new SaleInput { Lines = [new(p.Id, 3)] }); // 3000, 1 refunded
        foreach (var (sale, qty) in new[] { (b, 1), (c, 1) })
            await app.Run(s => s.GetRequiredService<Ledger>().Refund(owner.Id, sale.Id,
                new() { [app.Query(db => db.SaleLines.Single(l => l.SaleId == sale.Id).Id)] = qty }, "Returned"));
        var lastMonth = DateTime.Now.AddMonths(-1);
        var period = lastMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        await app.Run(s => s.GetRequiredService<AppDb>().Sales.ExecuteUpdateAsync(x => x.SetProperty(v => v.CreatedAt, lastMonth)));
        var browser = await app.SignedIn(owner);

        var index = (await browser.Page("/einvoice")).GetProperty("props");
        Assert.Equal(3, index.GetProperty("months")[0].GetProperty("pending_sales").GetInt32());

        await browser.Post("/einvoice/consolidate", new { period });

        var batch = app.Query(db => db.ConsolidatedEinvoices.Single());
        Assert.Equal((2, 4000L), (batch.SaleCount, batch.TotalSen));
        var doc = Doc();
        Assert.Equal(($"CON-{branch.Id}-{period}", Status.Submitted, ConsolidatedEinvoice.MorphType), (doc.Number, doc.Status, doc.EinvoiceableType));
        var sent = Assert.Single(Fake.Submitted);
        Assert.True(sent.Consolidated);
        Assert.Equal(Builder.GeneralPublicTin, sent.Buyer.Tin);
        Assert.Equal(40.00m, sent.GrandTotal);
        Assert.All(sent.Lines, l => Assert.Equal(["004"], l.ClassificationCodes));
        Assert.Equal([$"Receipt {a.Number}", $"Receipt {c.Number}"], sent.Lines.Select(l => l.Description));

        var month = (await browser.Page("/einvoice")).GetProperty("props").GetProperty("months")[0];
        Assert.Equal("submitted", month.GetProperty("einvoice").GetProperty("status").GetString());
        Assert.Equal(2, month.GetProperty("batch").GetProperty("sale_count").GetInt32());
    }

    [Fact]
    public async Task Consolidating_the_current_month_is_a_validation_error()
    {
        var browser = await app.SignedIn(owner);

        await browser.Post("/einvoice/consolidate", new { period = DateTime.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) });

        Assert.True((await browser.Errors()).TryGetProperty("period", out _));
        Assert.Equal(0, app.Query(db => db.ConsolidatedEinvoices.Count()));
    }

    [Fact]
    public async Task Disabled_driver_refuses_and_records_nothing()
    {
        var customer = new Customer { Name = "Acme", Tin = "C9999999999" };
        app.Seed(customer);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new((await Stocked()).Id, 1)] });

        var error = await Assert.ThrowsAsync<EInvoiceException>(() => app.Run(s =>
            new EInvoiceService(s.GetRequiredService<AppDb>(), new DisabledDriver(), s.GetRequiredService<Clock>()).Submit(Sale.MorphType, sale.Id)));

        Assert.Equal("E-invoicing is not enabled on this server.", error.Message);
        Assert.Equal(0, app.Query(db => db.EInvoiceDocuments.Count()));
    }

    [Fact]
    public async Task Builder_totals_equal_the_sale_totals()
    {
        var customer = new Customer { Name = "Acme", Tin = "C9999999999" };
        app.Seed(customer);
        var taxed = await Stocked(333, taxRateBp: 800);
        var plain = await Stocked(1250);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new(taxed.Id, 3), new(plain.Id, 2)], DiscountSen = 101 });

        var doc = await app.Run(s => Builder.ForSale(s.GetRequiredService<AppDb>(), sale.Id));

        Assert.Equal(sale.TotalSen / 100m, doc.GrandTotal);
        Assert.Equal((sale.SubtotalSen - sale.DiscountSen) / 100m, doc.Subtotal);
        Assert.Equal(sale.TaxSen / 100m, doc.Taxes.Sum(t => t.Amount));
        Assert.Equal(doc.Subtotal, doc.Lines.Sum(l => l.Subtotal - l.Discount));
        Assert.Equal(doc.Subtotal, doc.Taxes.Sum(t => t.TaxableAmount));
        Assert.Equal(["01", "06"], doc.Taxes.Select(t => t.Code));
        Assert.Equal(sale.DiscountSen / 100m, doc.Lines.Sum(l => l.Discount));
    }

    /// Records requests and answers them like LHDN's API would.
    sealed class FakeLhdn : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Auth, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            var path = request.RequestUri!.AbsolutePath;
            var json = path switch
            {
                "/connect/token" => """{"access_token":"tok","expires_in":3600}""",
                "/api/v1.0/documentsubmissions" => """{"submissionUid":"S1","acceptedDocuments":[{"uuid":"U1","invoiceCodeNumber":"X"}],"rejectedDocuments":[]}""",
                "/api/v1.0/documents/U1/details" => """{"status":"Valid","longId":"L1","dateTimeValidated":"2026-12-01T02:00:00Z"}""",
                "/api/v1.0/documents/state/U1/state" => """{"uuid":"U1","status":"Cancelled"}""",
                _ => null,
            };
            return new HttpResponseMessage(json is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(json ?? "") };
        }
    }

    [Fact]
    public async Task MyInvois_client_sends_the_documented_request_shapes()
    {
        var customer = new Customer { Name = "Acme", Tin = "C9999999999" };
        app.Seed(customer);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new((await Stocked()).Id, 1)] });
        var secrets = app.Services.GetRequiredService<EInvoiceSecrets>();
        var setting = new EInvoiceSetting { Id = 7, Tin = "C1234567890", Environment = "sandbox", Unsigned = true, ClientId = secrets.Protect("cid"), ClientSecret = secrets.Protect("csecret") };
        var lhdn = new FakeLhdn();
        var driver = new MyInvoisDriver(secrets, TimeProvider.System, lhdn);
        var document = await app.Run(s => Builder.ForSale(s.GetRequiredService<AppDb>(), sale.Id));

        var submitted = await driver.Submit(setting, document);
        var status = await driver.Status(setting, "U1");
        await driver.Cancel(setting, "U1", "Wrong buyer");

        Assert.Equal((true, "S1", "U1"), (submitted.Accepted, submitted.SubmissionUid, submitted.Uuid));
        Assert.Equal((Status.Valid, "L1"), (status.Status, status.LongId));
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0), status.ValidatedAt);

        var token = lhdn.Requests[0];
        Assert.Equal((HttpMethod.Post, "https://preprod-api.myinvois.hasil.gov.my/connect/token"), (token.Method, token.Url));
        Assert.Equal("client_id=cid&client_secret=csecret&grant_type=client_credentials&scope=InvoicingAPI", token.Body);
        Assert.Single(lhdn.Requests, r => r.Url.EndsWith("/connect/token")); // the token is cached

        var submit = lhdn.Requests[1];
        Assert.Equal((HttpMethod.Post, "https://preprod-api.myinvois.hasil.gov.my/api/v1.0/documentsubmissions", "Bearer tok"), (submit.Method, submit.Url, submit.Auth));
        var entry = JsonNode.Parse(submit.Body)!["documents"]![0]!;
        var ubl = Encoding.UTF8.GetString(Convert.FromBase64String((string)entry["document"]!));
        Assert.Equal(("JSON", sale.Number), ((string?)entry["format"], (string?)entry["codeNumber"]));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ubl))), (string?)entry["documentHash"]);
        var invoice = JsonNode.Parse(ubl)!["Invoice"]![0]!;
        Assert.Equal(("01", "1.0"), ((string?)invoice["InvoiceTypeCode"]![0]!["_"], (string?)invoice["InvoiceTypeCode"]![0]!["listVersionID"]));
        Assert.Equal("C9999999999", (string?)invoice["AccountingCustomerParty"]![0]!["Party"]![0]!["PartyIdentification"]![0]!["ID"]![0]!["_"]);
        Assert.Equal(sale.TotalSen / 100m, (decimal)invoice["LegalMonetaryTotal"]![0]!["PayableAmount"]![0]!["_"]!);

        Assert.Equal((HttpMethod.Get, "https://preprod-api.myinvois.hasil.gov.my/api/v1.0/documents/U1/details"), (lhdn.Requests[2].Method, lhdn.Requests[2].Url));
        var cancel = lhdn.Requests[3];
        Assert.Equal((HttpMethod.Put, "https://preprod-api.myinvois.hasil.gov.my/api/v1.0/documents/state/U1/state"), (cancel.Method, cancel.Url));
        Assert.Equal("""{"status":"cancelled","reason":"Wrong buyer"}""", cancel.Body);
    }

    [Fact]
    public async Task MyInvois_client_refuses_signed_settings_without_calling_lhdn()
    {
        var customer = new Customer { Name = "Acme", Tin = "C9999999999" };
        app.Seed(customer);
        var sale = await Sell(new SaleInput { CustomerId = customer.Id, Lines = [new((await Stocked()).Id, 1)] });
        var lhdn = new FakeLhdn();
        var driver = new MyInvoisDriver(app.Services.GetRequiredService<EInvoiceSecrets>(), TimeProvider.System, lhdn);
        var document = await app.Run(s => Builder.ForSale(s.GetRequiredService<AppDb>(), sale.Id));

        await Assert.ThrowsAsync<EInvoiceException>(() => driver.Submit(new EInvoiceSetting { Environment = "sandbox", Unsigned = false }, document));

        Assert.Empty(lhdn.Requests);
    }

    [Fact]
    public async Task Settings_are_saved_encrypted_and_activated()
    {
        var browser = await app.SignedIn(owner);

        await browser.Post("/einvoice/settings", new { environment = "production", client_id = "prod-id", client_secret = "prod-secret", unsigned = true });

        var settings = app.Query(db => db.EInvoiceSettings.OrderBy(s => s.Id).ToList());
        var prod = settings.Single(s => s.Environment == "production");
        Assert.True(prod.Active);
        Assert.False(prod.Unsigned); // production is always signed
        Assert.False(settings.Single(s => s.Environment == "sandbox").Active);
        Assert.NotEqual("prod-secret", prod.ClientSecret);
        Assert.Equal("prod-secret", app.Services.GetRequiredService<EInvoiceSecrets>().Unprotect(prod.ClientSecret));
        var listed = (await browser.Page("/einvoice")).GetProperty("props").GetProperty("settings");
        Assert.False(listed[0].TryGetProperty("client_id", out _));
    }
}
