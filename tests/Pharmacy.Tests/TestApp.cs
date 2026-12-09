using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;

namespace Pharmacy.Tests;

/// The app on a fresh in-memory SQLite database, so tests seed exactly the rows they need.
public sealed class TestApp : WebApplicationFactory<Program>
{
    readonly SqliteConnection keepAlive = new($"Data Source=file:{Guid.NewGuid():N}?mode=memory&cache=shared");

    public string Storage { get; } = Directory.CreateTempSubdirectory("pharmacy-storage").FullName;

    public TestApp()
    {
        keepAlive.Open();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        db.Database.EnsureCreated();
        foreach (var role in Roles.All) db.Roles.Add(new Role { Name = role });
        db.SaveChanges();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Driver"] = "sqlite",
            ["ConnectionStrings:Default"] = keepAlive.ConnectionString,
            ["Storage:App"] = Storage,
            ["EInvoice:Driver"] = "fake",
            ["App:Url"] = "http://localhost",
        }));
    }

    /// Runs code with the app's services in a fresh scope, as an artisan command or a job would.
    public async Task<T> Run<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    public Task Run(Func<IServiceProvider, Task> work) => Run(async s => { await work(s); return 0; });

    public T Query<T>(Func<AppDb, T> query)
    {
        using var scope = Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<AppDb>());
    }

    public void Seed(params object[] rows)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        db.AddRange(rows);
        db.SaveChanges();
    }

    public Branch Branch(string name = "Main", string? tin = null)
    {
        var branch = new Branch { Name = name, Tin = tin };
        Seed(branch);
        return branch;
    }

    /// A staff member with a role, verified, password "secret-password".
    public User Staff(Branch branch, string role, string email = "")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var user = new User
        {
            Name = role,
            Email = email == "" ? $"{role}{Guid.NewGuid():N}@pharmacy.test" : email,
            Password = BCrypt.Net.BCrypt.HashPassword("secret-password", 4),
            BranchId = branch.Id,
            EmailVerifiedAt = DateTime.Now,
        };
        db.Users.Add(user);
        db.SaveChanges();
        db.UserRoles.Add(new UserRole { ModelId = user.Id, RoleId = db.Roles.Single(r => r.Name == role).Id });
        db.SaveChanges();
        return user;
    }

    public async Task<Browser> Browser()
    {
        var browser = new Browser(CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));
        await browser.Get("/login");
        return browser;
    }

    public async Task<Browser> SignedIn(User user)
    {
        var browser = await Browser();
        await browser.SignIn(user.Email);
        return browser;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        keepAlive.Dispose();
        if (Directory.Exists(Storage)) Directory.Delete(Storage, recursive: true);
    }
}

/// An Inertia client: keeps the XSRF token the app hands out and sends it back, as `@inertiajs/core` does.
public sealed class Browser(HttpClient http)
{
    string? xsrf;

    public HttpClient Client => http;

    async Task<HttpResponseMessage> Send(HttpRequestMessage request, bool inertia)
    {
        request.Headers.Referrer = new Uri(http.BaseAddress!, "/back");
        if (inertia)
        {
            request.Headers.Add("X-Inertia", "true");
            request.Headers.TryAddWithoutValidation("X-Inertia-Version", Http.Vite.Version());
        }
        if (xsrf is not null) request.Headers.Add("X-XSRF-TOKEN", xsrf);
        var response = await http.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.FirstOrDefault(c => c.StartsWith("XSRF-TOKEN=")) is { } cookie)
            xsrf = Uri.UnescapeDataString(cookie.Split(';')[0]["XSRF-TOKEN=".Length..]);
        return response;
    }

    public Task<HttpResponseMessage> Get(string url, bool inertia = false) => Send(new HttpRequestMessage(HttpMethod.Get, url), inertia);

    public Task<HttpResponseMessage> Post(string url, object body) => Visit(HttpMethod.Post, url, body);

    /// An Inertia form visit with any method: JSON, or a multipart form when given HttpContent.
    public Task<HttpResponseMessage> Visit(HttpMethod method, string url, object? body = null) =>
        Send(new HttpRequestMessage(method, url) { Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)) }, inertia: true);

    /// The Inertia page object for an Inertia visit.
    public async Task<JsonElement> Page(string url)
    {
        var response = await Get(url, inertia: true);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }

    /// The validation errors flashed by the last failed post, as the next page shows them.
    public async Task<JsonElement> Errors() => (await Page("/dashboard")).GetProperty("props").GetProperty("errors");

    public async Task SignIn(string email, string password = "secret-password")
    {
        var response = await Post("/login", new { email, password, remember = false });
        Assert.Equal("/dashboard", response.Headers.Location?.OriginalString);
    }
}
