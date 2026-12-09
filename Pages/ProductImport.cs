using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `ProductImportController`: bulk create or update products from a CSV. Rows match existing products by barcode,
/// else by name + strength. All rows are validated first; nothing is saved if any row is wrong.
public static class ProductImport
{
    public static readonly string[] Columns = ["name", "generic_name", "strength", "form", "poison_group", "barcode", "mal_reg_no", "unit", "price", "tax_rate", "reorder_level"];
    const int MaxFileKb = 5120;

    public static void Map(RouteGroupBuilder staff)
    {
        var catalogue = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        catalogue.MapGet("/products/import", Create);
        catalogue.MapGet("/products/import/template", Template);
        catalogue.MapPost("/products/import", Store);
    }

    public static IResult Create() => Inertia.Render("products/Import", new() { ["columns"] = Columns });

    public static IResult Template()
    {
        string[] example = ["Panadol", "Paracetamol", "500 mg", "Tablet", "none", "9556000000011", "MAL19990001A", "tablet", "0.30", "0", "100"];
        var csv = Csv.Line(Columns) + Csv.Line(example);
        return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv", "products-template.csv");
    }

    sealed record Row(string Name, string? GenericName, string? Strength, string? Form, string PoisonGroup, string? Barcode,
        string? MalRegNo, string Unit, int PriceSen, int TaxRateBp, int ReorderLevel);

    public static async Task<IResult> Store(HttpContext context, AppDb db, Audit audit)
    {
        var form = await Form.Read(context);
        var text = await ReadFile(context, form);
        var records = Csv.Parse(text);
        var header = records.Count == 0 ? [] : records[0].Select(h => h.Trim('﻿', ' ').ToLowerInvariant()).ToList();
        var missing = new[] { "name", "price" }.Except(header).ToList();
        if (missing.Count > 0)
            throw new InvalidException("file", context.T("Missing columns: :columns. Download the template for the expected layout.", new { columns = string.Join(", ", missing) }));

        var rows = new List<Row>();
        var errors = new List<string>();
        for (var i = 1; i < records.Count; i++)
        {
            var cells = records[i];
            if (cells.All(c => c.Trim() == "")) continue;
            // A cell past the end of a short row is null, as `array_pad` leaves it.
            string? Raw(string column) => header.IndexOf(column) is var at and >= 0 && at < cells.Count ? cells[at] : null;
            var row = ParseRow(context, Raw, out var messages);
            errors.AddRange(messages.Select(m => context.T("Row :line: :message", new { line = i + 1, message = m })));
            if (row is not null) rows.Add(row);
        }
        // Inertia shows the first error per field (`withAllErrors` is off), as the PHP app does.
        if (errors.Count > 0) throw new InvalidException("file", errors[0]);

        var (created, updated) = await Save(db, rows);
        audit.Record(context.Staff(), "products.imported", data: new Dictionary<string, object?> { ["created"] = created, ["updated"] = updated });
        await db.SaveChangesAsync();
        context.Success("Imported: :created new, :updated updated.", new { created, updated });
        return Results.Redirect("/products");
    }

    /// `file|mimes:csv,txt|max:5120`: a text file (no NUL bytes) of at most 5 MB.
    static async Task<string> ReadFile(HttpContext context, Form form)
    {
        var v = context.Rules(form);
        var upload = form.Files?.GetFile("file");
        if (upload is null) v.Fail("file", v.Message("required", "file"));
        else if (upload.Length > MaxFileKb * 1024L) v.Fail("file", v.Message("max.file", "file", new { max = MaxFileKb }));
        v.Check();

        using var buffer = new MemoryStream();
        await upload!.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        if (Array.IndexOf(bytes, (byte)0) >= 0) throw new InvalidException("file", v.Message("mimes", "file", new { values = "csv, txt" }));
        return Encoding.UTF8.GetString(bytes);
    }

    /// One CSV row as the product it describes, validated with the PHP rules; null with messages when invalid.
    static Row? ParseRow(HttpContext context, Func<string, string?> raw, out List<string> messages)
    {
        string? Cell(string column) => raw(column)?.Trim() is { Length: > 0 } t ? t : null;
        var values = new JsonObject
        {
            ["name"] = raw("name")?.Trim() ?? "",
            ["poison_group"] = Cell("poison_group") ?? PoisonGroup.None,
            ["price_sen"] = Number(raw("price")) is { } p ? (long)Math.Round(p * 100, MidpointRounding.AwayFromZero) : null,
            ["tax_rate_bp"] = Number(raw("tax_rate") ?? "0") is { } t ? (long)Math.Round(t * 100, MidpointRounding.AwayFromZero) : null,
            ["reorder_level"] = Number(raw("reorder_level") ?? "0") is { } level ? (long)Math.Truncate(level) : null,
        };
        var v = context.Rules(new Form(values));
        var name = v.Text("name", required: true);
        var group = v.In("poison_group", PoisonGroup.All);
        var price = v.Integer("price_sen", required: true, min: 0, max: int.MaxValue);
        var tax = v.Integer("tax_rate_bp", required: true, min: 0, max: 10000);
        var reorder = v.Integer("reorder_level", required: true, min: 0, max: int.MaxValue);
        messages = [];
        try { v.Check(); }
        catch (InvalidException invalid)
        {
            messages = [.. invalid.Errors.Values];
            return null;
        }
        return new Row(name!, Cell("generic_name"), Cell("strength"), Cell("form"), group!, Cell("barcode"), Cell("mal_reg_no"),
            Cell("unit") ?? "unit", (int)price!.Value, (int)tax!.Value, (int)reorder!.Value);
    }

    /// PHP's `is_numeric` then `(float)`: a finite decimal number, surrounding whitespace allowed.
    static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

    /// One row at a time in a transaction, so a later row matches a product an earlier row created.
    static async Task<(int Created, int Updated)> Save(AppDb db, List<Row> rows)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var (created, updated) = (0, 0);
        foreach (var row in rows)
        {
            var existing = row.Barcode is not null
                ? await db.Products.FirstOrDefaultAsync(p => p.Barcode == row.Barcode)
                : await db.Products.FirstOrDefaultAsync(p => p.Name == row.Name && p.Strength == row.Strength);
            var product = existing ?? db.Products.Add(new Product()).Entity;
            product.Name = row.Name;
            product.GenericName = row.GenericName;
            product.Strength = row.Strength;
            product.Form = row.Form;
            product.PoisonGroup = row.PoisonGroup;
            product.Barcode = row.Barcode;
            product.MalRegNo = row.MalRegNo;
            product.Unit = row.Unit;
            product.PriceSen = row.PriceSen;
            product.TaxRateBp = row.TaxRateBp;
            product.ReorderLevel = row.ReorderLevel;
            await db.SaveChangesAsync();
            if (existing is null) created++;
            else updated++;
        }
        await transaction.CommitAsync();
        return (created, updated);
    }
}

/// RFC 4180 CSV as PHP's `fgetcsv`/`fputcsv` read and write it: quoted fields with doubled quotes, commas and
/// line breaks inside quotes, LF or CRLF line ends. A blank line is a record of one empty field.
public static class Csv
{
    public static List<List<string>> Parse(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { record.Add(field.ToString()); field.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record.Add(field.ToString());
                field.Clear();
                records.Add(record);
                record = [];
            }
            else field.Append(c);
        }
        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }
        return records;
    }

    /// `fputcsv`: quotes a field holding a comma, quote, space, tab or line break.
    public static string Line(IEnumerable<string> fields) =>
        string.Join(",", fields.Select(f => f.IndexOfAny([',', '"', ' ', '\t', '\r', '\n']) >= 0 ? $"\"{f.Replace("\"", "\"\"")}\"" : f)) + "\n";
}
