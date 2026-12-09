using System.Net;
using System.Text.Json;
using Pharmacy.Database;

namespace Pharmacy.Tests;

/// Stock, suppliers, goods receipts and purchase orders over HTTP: role gates, branch scoping, validation, stock effects.
public sealed class InventoryPagesTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;
    readonly Branch other;
    readonly User owner;
    readonly Supplier supplier = new() { Name = "Zuellig" };

    public InventoryPagesTests()
    {
        branch = app.Branch();
        other = app.Branch("Second");
        owner = app.Staff(branch, Roles.Owner);
        app.Seed(supplier);
    }

    public void Dispose() => app.Dispose();

    static DateOnly Today => PharmacyFlowTests.Today;

    Batch Stocked(Branch at, int qty, string name = "Panadol", int reorderLevel = 0)
    {
        var product = new Product { Name = name, Strength = "500 mg", PriceSen = 100, ReorderLevel = reorderLevel };
        app.Seed(product);
        var batch = new Batch { ProductId = product.Id, BatchNo = "B" + product.Id, ExpiryDate = Today.AddDays(30), CostSen = 50 };
        app.Seed(batch);
        app.Seed(new StockLevel { BranchId = at.Id, BatchId = batch.Id, Qty = qty });
        return batch;
    }

    int OnHand(Branch at, Batch batch) =>
        app.Query(db => db.StockLevels.Where(l => l.BranchId == at.Id && l.BatchId == batch.Id).Select(l => l.Qty).FirstOrDefault());

    static JsonElement Props(JsonElement page) => page.GetProperty("props");

    [Fact]
    public async Task Stock_index_lists_only_this_branch_with_the_row_shape_the_page_needs()
    {
        var mine = Stocked(branch, 40);
        Stocked(other, 9, "Elsewhere");
        var cashier = await app.SignedIn(app.Staff(branch, Roles.Cashier));

        var props = Props(await cashier.Page("/stock"));

        var row = Assert.Single(props.GetProperty("levels").GetProperty("data").EnumerateArray());
        Assert.Equal(mine.Id, row.GetProperty("batch_id").GetInt64());
        Assert.Equal("Panadol 500 mg", row.GetProperty("product").GetString());
        Assert.Equal(30, row.GetProperty("days_left").GetInt32());
        Assert.Equal(Today.AddDays(30).ToString("yyyy-MM-dd"), row.GetProperty("expiry_date").GetString());
        Assert.False(props.GetProperty("canAdjust").GetBoolean());
        Assert.Equal("Stock take correction", props.GetProperty("reasons").GetProperty("count").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.Get("/stock/movements", inertia: true)).StatusCode);
    }

    [Fact]
    public async Task Stock_count_adjusts_to_the_counted_qty_and_write_offs_need_a_qty()
    {
        var batch = Stocked(branch, 40);
        var browser = await app.SignedIn(owner);

        await browser.Post($"/stock/{batch.Id}/adjust", new { reason = "count", counted = 35, note = "Shelf count" });
        Assert.Equal(35, OnHand(branch, batch));

        await browser.Post($"/stock/{batch.Id}/adjust", new { reason = "damaged" });
        Assert.True((await browser.Errors()).TryGetProperty("qty", out _));
        await browser.Post($"/stock/{batch.Id}/adjust", new { reason = "count" });
        Assert.Equal("The counted field is required when reason is count.", (await browser.Errors()).GetProperty("counted").GetString());

        await browser.Post($"/stock/{batch.Id}/adjust", new { reason = "damaged", qty = 5 });
        Assert.Equal(30, OnHand(branch, batch));
        var movements = Props(await browser.Page("/stock/movements?type=adjustment")).GetProperty("movements").GetProperty("data");
        Assert.Equal(2, movements.GetArrayLength());
        Assert.Equal(batch.BatchNo, movements[0].GetProperty("batch").GetProperty("batch_no").GetString());
        Assert.Equal("Panadol", movements[0].GetProperty("batch").GetProperty("product").GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await browser.Post("/stock/999999/adjust", new { reason = "damaged", qty = 1 })).StatusCode);
        var assistant = await app.SignedIn(app.Staff(branch, Roles.Assistant));
        Assert.Equal(HttpStatusCode.Forbidden, (await assistant.Post($"/stock/{batch.Id}/adjust", new { reason = "damaged", qty = 1 })).StatusCode);
    }

    [Fact]
    public async Task Transfer_moves_stock_to_the_other_branch()
    {
        var batch = Stocked(branch, 10);
        var browser = await app.SignedIn(owner);

        var form = Props(await browser.Page("/stock/transfer"));
        Assert.Equal("Second", Assert.Single(form.GetProperty("branches").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal("10 left", form.GetProperty("batches")[0].GetProperty("hint").GetString());

        var response = await browser.Post("/stock/transfer", new { to_branch_id = other.Id, lines = new[] { new { batch_id = batch.Id, qty = 4 } } });
        Assert.Equal("/stock/movements", response.Headers.Location?.OriginalString);
        Assert.Equal(6, OnHand(branch, batch));
        Assert.Equal(4, OnHand(other, batch));

        await browser.Post("/stock/transfer", new { to_branch_id = other.Id, lines = new[] { new { batch_id = batch.Id, qty = 1 }, new { batch_id = batch.Id, qty = 1 } } });
        Assert.True((await browser.Errors()).TryGetProperty("lines.1.batch_id", out _));
        await browser.Post("/stock/transfer", new { to_branch_id = branch.Id, lines = new[] { new { batch_id = batch.Id, qty = 1 } } });
        Assert.True((await browser.Errors()).TryGetProperty("to_branch_id", out _));
        Assert.Equal(6, OnHand(branch, batch));
    }

    [Fact]
    public async Task Suppliers_are_validated_and_listed()
    {
        var browser = await app.SignedIn(app.Staff(branch, Roles.Assistant));

        await browser.Post("/suppliers", new { name = "", email = "not-an-email" });
        var errors = await browser.Errors();
        Assert.True(errors.TryGetProperty("name", out _));
        Assert.True(errors.TryGetProperty("email", out _));

        await browser.Post("/suppliers", new { name = "Apex", tin = "C123" });
        var names = Props(await browser.Page("/suppliers")).GetProperty("suppliers").EnumerateArray().Select(s => s.GetProperty("name").GetString());
        Assert.Equal(["Apex", "Zuellig"], names);

        var cashier = await app.SignedIn(app.Staff(branch, Roles.Cashier));
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.Get("/suppliers", inertia: true)).StatusCode);
    }

    [Fact]
    public async Task Purchase_order_to_goods_received()
    {
        var batch = Stocked(branch, 2, reorderLevel: 10);
        var productId = batch.ProductId;
        var browser = await app.SignedIn(owner);

        var suggested = Props(await browser.Page("/purchase-orders/create")).GetProperty("suggested")[0];
        Assert.Equal(18, suggested.GetProperty("qty").GetInt32()); // 2 × reorder level − on hand
        Assert.Equal(50, suggested.GetProperty("cost_sen").GetInt32());

        var created = await browser.Post("/purchase-orders", new { supplier_id = supplier.Id, lines = new[] { new { product_id = productId, qty = 30, cost_sen = 45 } } });
        var order = app.Query(db => db.PurchaseOrders.Single());
        Assert.Equal($"/purchase-orders/{order.Id}", created.Headers.Location?.OriginalString);
        Assert.Matches($@"^PO\d{{4}}-{order.Id:D5}$", order.Number);

        var list = Props(await browser.Page("/purchase-orders")).GetProperty("orders").GetProperty("data")[0];
        Assert.Equal(1350, list.GetProperty("total_sen").GetInt64());
        Assert.Equal(1, list.GetProperty("lines_count").GetInt32());

        await browser.Post($"/purchase-orders/{order.Id}/status", new { status = "ordered" });
        var show = Props(await browser.Page($"/purchase-orders/{order.Id}")).GetProperty("order");
        Assert.Equal("ordered", show.GetProperty("status").GetString());
        Assert.Equal("500 mg", show.GetProperty("lines")[0].GetProperty("product").GetProperty("strength").GetString());
        Assert.Equal("Zuellig", show.GetProperty("supplier").GetProperty("name").GetString());

        var receive = Props(await browser.Page($"/receipts/create?purchase_order={order.Id}")).GetProperty("order");
        Assert.Equal(order.Id, receive.GetProperty("id").GetInt64());

        await browser.Post("/receipts", new
        {
            supplier_id = supplier.Id,
            purchase_order_id = order.Id,
            received_on = Today.ToString("yyyy-MM-dd"),
            payment_status = "pending",
            lines = new[] { new { product_id = productId, batch_no = "NEW1", expiry_date = Today.ToString("yyyy-MM-dd"), qty = 30, cost_sen = 45 } },
        });
        Assert.True((await browser.Errors()).TryGetProperty("lines.0.expiry_date", out _));

        var stored = await browser.Post("/receipts", new
        {
            supplier_id = supplier.Id,
            purchase_order_id = order.Id,
            received_on = Today.ToString("yyyy-MM-dd"),
            payment_status = "pending",
            lines = new[] { new { product_id = productId, batch_no = "NEW1", expiry_date = Today.AddYears(1).ToString("yyyy-MM-dd"), qty = 30, cost_sen = 45 } },
        });
        Assert.Equal("/receipts", stored.Headers.Location?.OriginalString);
        Assert.Equal("received", app.Query(db => db.PurchaseOrders.Single().Status));
        Assert.Equal(32, app.Query(db => db.StockLevels.Where(l => l.BranchId == branch.Id).Sum(l => l.Qty)));
        var receipt = Props(await browser.Page("/receipts")).GetProperty("receipts").GetProperty("data")[0];
        Assert.Equal("Zuellig", receipt.GetProperty("supplier").GetProperty("name").GetString());
        Assert.Equal(1350, receipt.GetProperty("total_sen").GetInt64());

        await browser.Post($"/purchase-orders/{order.Id}/status", new { status = "cancelled" });
        Assert.Equal("A received order can’t be marked cancelled.", (await browser.Errors()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Another_branchs_purchase_order_is_not_found()
    {
        var elsewhere = app.Staff(other, Roles.Owner);
        var order = new PurchaseOrder { BranchId = other.Id, SupplierId = supplier.Id, Number = "PO0001-00001", UserId = elsewhere.Id };
        app.Seed(order);
        var browser = await app.SignedIn(owner);

        Assert.Equal(HttpStatusCode.NotFound, (await browser.Get($"/purchase-orders/{order.Id}", inertia: true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.Post($"/purchase-orders/{order.Id}/status", new { status = "ordered" })).StatusCode);
        Assert.Equal(0, Props(await browser.Page("/purchase-orders")).GetProperty("orders").GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, Props(await browser.Page($"/receipts/create?purchase_order={order.Id}")).GetProperty("order").ValueKind);
    }
}
