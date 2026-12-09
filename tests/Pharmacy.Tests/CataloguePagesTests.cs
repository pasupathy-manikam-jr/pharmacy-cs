using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Pharmacy.Database;
using Pharmacy.Pages;

namespace Pharmacy.Tests;

/// Products (with the picture upload and the CSV import), prescriptions, the Poisons Act registers and the audit log.
public sealed class CataloguePagesTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;

    public CataloguePagesTests() => branch = app.Branch();

    public void Dispose() => app.Dispose();

    static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0];

    /// The multipart post `products/Form.vue` sends: fields, a spoofed PUT for updates, the picture.
    static MultipartFormDataContent ProductForm(bool update, (string Name, byte[] Bytes)? image = null, bool removeImage = false, int priceSen = 30)
    {
        var form = new MultipartFormDataContent();
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["name"] = "Panadol",
            ["generic_name"] = "Paracetamol",
            ["strength"] = "500 mg",
            ["form"] = "",
            ["poison_group"] = "none",
            ["barcode"] = "",
            ["mal_reg_no"] = "",
            ["unit"] = "tablet",
            ["price_sen"] = $"{priceSen}",
            ["tax_rate_bp"] = "0",
            ["reorder_level"] = "100",
            ["is_active"] = "1",
            ["remove_image"] = removeImage ? "1" : "0",
        }) form.Add(new StringContent(value), key);
        if (update) form.Add(new StringContent("put"), "_method");
        if (image is { } file)
        {
            var content = new ByteArrayContent(file.Bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "image", file.Name);
        }
        return form;
    }

    static MultipartFormDataContent CsvUpload(string csv)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(content, "file", "p.csv");
        return form;
    }

    string Disk(string relative) => Path.Combine(app.Storage, "public", relative);

    [Fact]
    public async Task Product_image_upload_replace_reject_and_remove()
    {
        var browser = await app.SignedIn(app.Staff(branch, Roles.Assistant));

        var created = await browser.Visit(HttpMethod.Post, "/products", ProductForm(update: false, image: ("a.png", Png)));
        Assert.Equal("/products", created.Headers.Location?.OriginalString);
        var product = app.Query(db => db.Products.Single());
        Assert.Matches(@"^products/[0-9a-f]{32}\.png$", product.ImagePath);
        Assert.True(File.Exists(Disk(product.ImagePath!)));
        Assert.Equal($"/storage/{product.ImagePath}", product.ImageUrl);

        await browser.Visit(HttpMethod.Post, $"/products/{product.Id}", ProductForm(update: true, image: ("b.jpg", Jpeg)));
        var replaced = app.Query(db => db.Products.Single()).ImagePath!;
        Assert.EndsWith(".jpg", replaced);
        Assert.False(File.Exists(Disk(product.ImagePath!)));

        // An SVG named .png is still not an image.
        await browser.Visit(HttpMethod.Post, $"/products/{product.Id}", ProductForm(update: true, image: ("evil.png", Encoding.UTF8.GetBytes("<svg/>"))));
        Assert.Equal("The image field must be an image.", (await browser.Errors()).GetProperty("image").GetString());
        Assert.Equal(replaced, app.Query(db => db.Products.Single()).ImagePath);

        await browser.Visit(HttpMethod.Post, $"/products/{product.Id}", ProductForm(update: true, removeImage: true));
        Assert.Null(app.Query(db => db.Products.Single()).ImagePath);
        Assert.False(File.Exists(Disk(replaced)));
    }

    [Fact]
    public async Task Product_validation_and_price_change_audit()
    {
        var owner = app.Staff(branch, Roles.Owner);
        app.Seed(new Product { Name = "Other", Barcode = "123" });
        var product = new Product { Name = "Panadol", PriceSen = 30, Unit = "tablet", ReorderLevel = 100 };
        app.Seed(product);
        var browser = await app.SignedIn(owner);

        await browser.Visit(HttpMethod.Put, $"/products/{product.Id}", new { name = "", poison_group = "X", barcode = "123", unit = "tablet", price_sen = -1, tax_rate_bp = 0, reorder_level = 0 });
        var errors = await browser.Errors();
        Assert.Equal("The name field is required.", errors.GetProperty("name").GetString());
        Assert.True(errors.TryGetProperty("poison_group", out _));
        Assert.Equal("The barcode has already been taken.", errors.GetProperty("barcode").GetString());
        Assert.True(errors.TryGetProperty("price_sen", out _));

        await browser.Visit(HttpMethod.Post, $"/products/{product.Id}", ProductForm(update: true, priceSen: 35));
        var log = app.Query(db => db.AuditLogs.Single());
        Assert.Equal("product.updated", log.Action);
        Assert.Equal("""{"price_sen":35}""", log.Data);

        var edit = await browser.Page($"/products/{product.Id}/edit");
        Assert.Equal("products/Form", edit.GetProperty("component").GetString());
        Assert.Equal(6, edit.GetProperty("props").GetProperty("poisonGroups").GetArrayLength());
        var index = await browser.Page("/products?search=Pana");
        Assert.Equal(1, index.GetProperty("props").GetProperty("products").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Csv_import_validates_every_row_before_saving()
    {
        app.Seed(new Product { Name = "Panadol", Strength = "500 mg", Barcode = "9556000000011", PriceSen = 30 });
        var browser = await app.SignedIn(app.Staff(branch, Roles.Pharmacist));

        await browser.Visit(HttpMethod.Post, "/products/import", CsvUpload("name,price,poison_group\nGood,1.00,none\nBad,abc,none\n"));
        Assert.Equal("Row 3: The price sen field is required.", (await browser.Errors()).GetProperty("file").GetString());
        Assert.Equal(1, app.Query(db => db.Products.Count()));

        await browser.Visit(HttpMethod.Post, "/products/import", CsvUpload("barcode,price\n1,2\n"));
        Assert.StartsWith("Missing columns: name.", (await browser.Errors()).GetProperty("file").GetString());

        var csv = "﻿Name,strength,barcode,price,poison_group,reorder_level\r\n\"New, Drug\",10 mg,,2.50,C,5\r\n\r\nPanadol,500 mg,9556000000011,0.35,none,100\r\n";
        var response = await browser.Visit(HttpMethod.Post, "/products/import", CsvUpload(csv));
        Assert.Equal("/products", response.Headers.Location?.OriginalString);

        var created = app.Query(db => db.Products.Single(p => p.Name == "New, Drug"));
        Assert.Equal((250, "C", 5, "10 mg"), (created.PriceSen, created.PoisonGroup, created.ReorderLevel, created.Strength));
        Assert.Equal(35, app.Query(db => db.Products.Single(p => p.Name == "Panadol").PriceSen));
        Assert.Equal("""{"created":1,"updated":1}""", app.Query(db => db.AuditLogs.Single(l => l.Action == "products.imported").Data));
        var page = await browser.Page("/products");
        Assert.Equal("Imported: 1 new, 1 updated.", page.GetProperty("flash").GetProperty("toast").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Csv_template_round_trips_through_the_parser()
    {
        var browser = await app.SignedIn(app.Staff(branch, Roles.Assistant));

        var response = await browser.Get("/products/import/template");
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("products-template.csv", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        var records = Csv.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(ProductImport.Columns, records[0]);
        Assert.Equal("500 mg", records[1][2]);
        Assert.Equal([["a", "b \"c\"", "x\r\ny"], [""], ["z"]], Csv.Parse("a,\"b \"\"c\"\"\",\"x\r\ny\"\n\nz"));
    }

    [Fact]
    public async Task Register_filters_by_register_dates_and_branch()
    {
        var pharmacist = app.Staff(branch, Roles.Pharmacist);
        var other = app.Branch("Other");
        var product = new Product { Name = "Codeine", Strength = "30 mg", PoisonGroup = PoisonGroup.B };
        app.Seed(product);
        var batch = new Batch { ProductId = product.Id, BatchNo = "B1", ExpiryDate = PharmacyFlowTests.Today.AddYears(1) };
        app.Seed(batch);
        var sale = new Sale { BranchId = branch.Id, Number = "S1", UserId = pharmacist.Id, PaymentMethod = "card" };
        app.Seed(sale);
        var line = new SaleLine { SaleId = sale.Id, ProductId = product.Id, BatchId = batch.Id, Qty = 1 };
        app.Seed(line);
        PoisonRegisterEntry Entry(long branchId, string register, DateTime at, string name) => new()
        {
            BranchId = branchId,
            Register = register,
            SaleLineId = line.Id,
            ProductId = product.Id,
            BatchId = batch.Id,
            Qty = 1,
            CustomerName = name,
            PharmacistId = pharmacist.Id,
            CreatedAt = at,
        };
        app.Seed(
            Entry(branch.Id, "prescription_book", new DateTime(2026, 3, 10, 23, 59, 0), "In range"),
            Entry(branch.Id, "prescription_book", new DateTime(2026, 3, 11, 0, 0, 0), "After"),
            Entry(branch.Id, "dda", new DateTime(2026, 3, 10, 9, 0, 0), "Other register"),
            Entry(other.Id, "prescription_book", new DateTime(2026, 3, 10, 9, 0, 0), "Other branch"));
        var browser = await app.SignedIn(pharmacist);

        var props = (await browser.Page("/register?register=prescription_book&from=2026-03-01&to=2026-03-10")).GetProperty("props");

        var entry = Assert.Single(props.GetProperty("entries").EnumerateArray());
        Assert.Equal("In range", entry.GetProperty("customer_name").GetString());
        Assert.Equal("30 mg", entry.GetProperty("product").GetProperty("strength").GetString());
        Assert.Equal("B1", entry.GetProperty("batch").GetProperty("batch_no").GetString());
        Assert.Equal("pharmacist", entry.GetProperty("pharmacist").GetProperty("name").GetString());
        Assert.Equal("2026-03-01", props.GetProperty("filters").GetProperty("from").GetString());
        Assert.Equal(Register.Registers, props.GetProperty("registers").EnumerateArray().Select(r => r.GetString()));

        var defaults = (await browser.Page("/register")).GetProperty("props").GetProperty("filters");
        Assert.Equal("prescription_book", defaults.GetProperty("register").GetString());
        Assert.EndsWith("-01", defaults.GetProperty("from").GetString());

        await browser.Get("/register?register=bogus", inertia: true);
        Assert.True((await browser.Errors()).TryGetProperty("register", out _));
    }

    [Fact]
    public async Task Prescriptions_and_audit_are_branch_scoped()
    {
        var owner = app.Staff(branch, Roles.Owner);
        var other = app.Branch("Other");
        var customer = new Customer { Name = "Ali", IcNo = "900101" };
        app.Seed(customer);
        var mine = new Prescription { BranchId = branch.Id, CustomerId = customer.Id, PrescriberName = "Dr Tan", IssuedOn = PharmacyFlowTests.Today };
        app.Seed(mine, new Prescription { BranchId = other.Id, CustomerId = customer.Id, PrescriberName = "Dr Lee", IssuedOn = PharmacyFlowTests.Today });
        app.Seed(
            new Sale { BranchId = branch.Id, Number = "S1", UserId = owner.Id, PrescriptionId = mine.Id, PaymentMethod = "card" },
            new Sale { BranchId = branch.Id, Number = "S2", UserId = owner.Id, PrescriptionId = mine.Id, PaymentMethod = "card", Status = "refunded" },
            new AuditLog { BranchId = branch.Id, UserId = owner.Id, Action = "stock.adjusted", Data = """{"qty":-2}""", CreatedAt = DateTime.Now },
            new AuditLog { BranchId = other.Id, Action = "sale.refunded", CreatedAt = DateTime.Now });
        var browser = await app.SignedIn(owner);

        var rows = (await browser.Page("/prescriptions?search=9001")).GetProperty("props").GetProperty("prescriptions").GetProperty("data");
        var row = Assert.Single(rows.EnumerateArray());
        Assert.Equal("Dr Tan", row.GetProperty("prescriber_name").GetString());
        Assert.Equal(1, row.GetProperty("sales_count").GetInt32());
        Assert.Equal("Ali", row.GetProperty("customer").GetProperty("name").GetString());

        var audit = (await browser.Page("/audit?action=stock")).GetProperty("props");
        var log = Assert.Single(audit.GetProperty("logs").GetProperty("data").EnumerateArray());
        Assert.Equal(-2, log.GetProperty("data").GetProperty("qty").GetInt32());
        Assert.Equal("owner", log.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(["stock.adjusted"], audit.GetProperty("actions").EnumerateArray().Select(a => a.GetString()));
    }

    [Theory]
    [InlineData(Roles.Cashier, "/products", HttpStatusCode.Forbidden)]
    [InlineData(Roles.Cashier, "/products/import", HttpStatusCode.Forbidden)]
    [InlineData(Roles.Cashier, "/prescriptions", HttpStatusCode.Forbidden)]
    [InlineData(Roles.Assistant, "/register", HttpStatusCode.Forbidden)]
    [InlineData(Roles.Pharmacist, "/audit", HttpStatusCode.Forbidden)]
    [InlineData(Roles.Assistant, "/products/create", HttpStatusCode.OK)]
    [InlineData(Roles.Pharmacist, "/register", HttpStatusCode.OK)]
    [InlineData(Roles.Owner, "/audit", HttpStatusCode.OK)]
    [InlineData(Roles.Owner, "/products/999/edit", HttpStatusCode.NotFound)]
    public async Task Role_gates(string role, string url, HttpStatusCode expected)
    {
        var browser = await app.SignedIn(app.Staff(branch, role));

        var response = await browser.Get(url, inertia: true);

        Assert.Equal(expected, response.StatusCode);
    }
}
