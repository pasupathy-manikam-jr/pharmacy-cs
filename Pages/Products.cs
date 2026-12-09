using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `ProductController`: the shared catalogue (not branch scoped, as in PHP), with an optional picture per product.
public static class Products
{
    const int MaxImageKb = 2048;
    static readonly string[] AuditedFields = ["price_sen", "poison_group", "tax_rate_bp"];

    public static void Map(RouteGroupBuilder staff)
    {
        var catalogue = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        catalogue.MapGet("/products", Index);
        catalogue.MapGet("/products/create", Create);
        catalogue.MapPost("/products", Store);
        catalogue.MapGet("/products/{id:long}/edit", Edit);
        catalogue.MapMethods("/products/{id:long}", [HttpMethods.Put, HttpMethods.Patch], Update);
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var search = context.Request.Query["search"].ToString().Trim();
        var query = db.Products.AsNoTracking()
            .Where(p => search == "" || p.Name.Contains(search) || (p.GenericName != null && p.GenericName.Contains(search)) || p.Barcode == search);
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["name"] = p => p.Name,
            ["generic_name"] = p => p.GenericName,
            ["poison_group"] = p => p.PoisonGroup,
            ["barcode"] = p => p.Barcode,
            ["price_sen"] = p => p.PriceSen,
            ["reorder_level"] = p => p.ReorderLevel,
        }, "name", tieBreaker: p => p.Id);

        return Inertia.Render("products/Index", new()
        {
            ["sort"] = sort,
            ["products"] = await Paginator.Paginate(context, sorted),
            ["search"] = search,
        });
    }

    public static IResult Create() => FormPage(null);

    public static async Task<IResult> Edit(AppDb db, long id) => FormPage(await Find(db, id));

    static IResult FormPage(Product? product) =>
        Inertia.Render("products/Form", new() { ["product"] = product, ["poisonGroups"] = PoisonGroup.All });

    static async Task<Product> Find(AppDb db, long id) =>
        await db.Products.FirstOrDefaultAsync(p => p.Id == id) ?? throw new AbortException(404);

    public static async Task<IResult> Store(HttpContext context, AppDb db)
    {
        var product = new Product();
        var image = await Fill(context, db, product);
        db.Products.Add(product);
        var old = SyncImage(image, product);
        await db.SaveChangesAsync();
        DeleteImage(context, old);
        return Results.Redirect("/products");
    }

    public static async Task<IResult> Update(HttpContext context, AppDb db, Audit audit, long id)
    {
        var product = await Find(db, id);
        var image = await Fill(context, db, product);
        var changes = db.Entry(product).Properties
            .Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && AuditedFields.Contains(PhpNaming.Snake(p.Metadata.Name)))
            .ToDictionary(p => PhpNaming.Snake(p.Metadata.Name), p => p.CurrentValue);
        if (changes.Count > 0) audit.Record(context.Staff(), "product.updated", Morph.Product, product.Id, changes);
        var old = SyncImage(image, product);
        await db.SaveChangesAsync();
        DeleteImage(context, old);
        return Results.Redirect("/products");
    }

    /// What to do with the picture once the product saves: a new file (already written), remove it, or leave it.
    sealed record ImageChange(string? NewPath, bool Remove);

    /// Validates every field and the picture before anything is saved, then copies the fields onto the product.
    static async Task<ImageChange> Fill(HttpContext context, AppDb db, Product product)
    {
        var form = await Form.Read(context);
        var v = context.Rules(form);
        var name = v.Text("name", required: true);
        var genericName = v.Text("generic_name");
        var strength = v.Text("strength", max: 100);
        var dosageForm = v.Text("form", max: 100);
        var poisonGroup = v.In("poison_group", PoisonGroup.All, required: true);
        var barcode = v.Text("barcode", max: 100);
        if (barcode is not null && await db.Products.AnyAsync(p => p.Barcode == barcode && p.Id != product.Id))
            v.Fail("barcode", v.Message("unique", "barcode"));
        var malRegNo = v.Text("mal_reg_no", max: 100);
        var unit = v.Text("unit", required: true, max: 30);
        var price = v.Integer("price_sen", required: true, min: 0, max: int.MaxValue);
        var taxRate = v.Integer("tax_rate_bp", required: true, min: 0, max: 10000);
        var reorderLevel = v.Integer("reorder_level", required: true, min: 0, max: int.MaxValue);
        var isActive = form["is_active"] is null ? (bool?)null : v.Boolean("is_active");
        var removeImage = v.Boolean("remove_image");
        var upload = form.Files?.GetFile("image");
        var extension = upload is null ? null : await ImageExtension(v, upload);
        v.Check();

        product.Name = name!;
        product.GenericName = genericName;
        product.Strength = strength;
        product.Form = dosageForm;
        product.PoisonGroup = poisonGroup!;
        product.Barcode = barcode;
        product.MalRegNo = malRegNo;
        product.Unit = unit!;
        product.PriceSen = (int)price!.Value;
        product.TaxRateBp = (int)taxRate!.Value;
        product.ReorderLevel = (int)reorderLevel!.Value;
        if (isActive is { } active) product.IsActive = active;

        return new ImageChange(extension is null ? null : await Save(upload!, extension, context), removeImage);
    }

    /// `image|mimes:jpg,jpeg,png,webp|max:2048`, judged by the file's bytes as Laravel does, not its name.
    static async Task<string?> ImageExtension(Rules v, IFormFile upload)
    {
        var head = new byte[12];
        await using (var stream = upload.OpenReadStream()) _ = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
        string? extension = head switch
        {
            [0xFF, 0xD8, 0xFF, ..] => "jpg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "png",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P'] => "webp",
            _ => null,
        };
        if (extension is null) v.Fail("image", v.Message("image", "image"));
        else if (upload.Length > MaxImageKb * 1024L) v.Fail("image", v.Message("max.file", "image", new { max = MaxImageKb }));
        else return extension;
        return null;
    }

    /// Laravel's public disk (served at /storage), as Program.cs sets it up.
    static string PublicDisk(HttpContext context)
    {
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        var root = config["Storage:App"] ?? Path.Combine(context.RequestServices.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "storage/app");
        return Path.GetFullPath(Path.Combine(root, "public"));
    }

    /// `$file->store('products', 'public')`: a random name under products/ on the public disk.
    static async Task<string> Save(IFormFile upload, string extension, HttpContext context)
    {
        var relative = $"products/{Guid.NewGuid():N}.{extension}";
        var path = Path.Combine(PublicDisk(context), relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await upload.CopyToAsync(file);
        return relative;
    }

    /// Applies the picture change; returns the replaced file to delete once the product is saved.
    static string? SyncImage(ImageChange change, Product product)
    {
        var old = product.ImagePath;
        if (change.NewPath is not null) product.ImagePath = change.NewPath;
        else if (change.Remove) product.ImagePath = null;
        return old is not null && old != product.ImagePath ? old : null;
    }

    static void DeleteImage(HttpContext context, string? relative)
    {
        if (relative is null) return;
        var disk = PublicDisk(context);
        var path = Path.GetFullPath(Path.Combine(disk, relative));
        // Only ever inside the public disk, whatever the column holds.
        if (path.StartsWith(disk + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path)) File.Delete(path);
    }
}
