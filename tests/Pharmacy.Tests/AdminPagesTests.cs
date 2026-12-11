using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;

namespace Pharmacy.Tests;

/// Staff, branches and each user's own settings.
public sealed class AdminPagesTests
{
    [Theory]
    [InlineData("/users")]
    [InlineData("/branches")]
    public async Task Admin_pages_are_for_owners_only(string url)
    {
        using var app = new TestApp();
        var branch = app.Branch();
        var pharmacist = await app.SignedIn(app.Staff(branch, Roles.Pharmacist));
        var owner = await app.SignedIn(app.Staff(branch, Roles.Owner));

        Assert.Equal(HttpStatusCode.Forbidden, (await pharmacist.Get(url, inertia: true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Get(url, inertia: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pharmacist.Post("/users", new { name = "X", email = "x@pharmacy.test", password = "longenough", role = "owner" })).StatusCode);
    }

    [Fact]
    public async Task Owner_adds_staff_with_a_role_and_lists_only_their_branch()
    {
        using var app = new TestApp();
        var branch = app.Branch();
        app.Staff(app.Branch("Other"), Roles.Cashier, "elsewhere@pharmacy.test");
        var owner = app.Staff(branch, Roles.Owner);
        var browser = await app.SignedIn(owner);

        await browser.Post("/users", new { name = "Aminah", email = "aminah@pharmacy.test", password = "longenough", role = "cashier" });

        var created = app.Query(db => db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).Single(u => u.Email == "aminah@pharmacy.test"));
        Assert.Equal(branch.Id, created.BranchId);
        Assert.Equal(["cashier"], created.RoleNames);
        Assert.NotNull(created.EmailVerifiedAt);
        Assert.True(BCrypt.Net.BCrypt.Verify("longenough", created.Password));
        Assert.Equal(1, app.Query(db => db.AuditLogs.Count(a => a.Action == "user.created" && a.SubjectId == created.Id)));

        var users = (await browser.Page("/users")).GetProperty("props").GetProperty("users").EnumerateArray().ToList();
        Assert.DoesNotContain(users, u => u.GetProperty("email").GetString() == "elsewhere@pharmacy.test");
        Assert.Contains(users, u => u.GetProperty("email").GetString() == "aminah@pharmacy.test" && u.GetProperty("role").GetString() == "cashier");
    }

    [Fact]
    public async Task Short_password_and_taken_email_are_refused()
    {
        using var app = new TestApp();
        var branch = app.Branch();
        var owner = app.Staff(branch, Roles.Owner);
        var browser = await app.SignedIn(owner);

        await browser.Post("/users", new { name = "Aminah", email = owner.Email, password = "short", role = "chief" });

        var errors = await browser.Errors();
        Assert.Equal("The password field must be at least 8 characters.", errors.GetProperty("password").GetString());
        Assert.Equal("The email has already been taken.", errors.GetProperty("email").GetString());
        Assert.True(errors.TryGetProperty("role", out _));
    }

    [Fact]
    public async Task Owner_changes_a_role_but_not_their_own_and_not_in_another_branch()
    {
        using var app = new TestApp();
        var branch = app.Branch();
        var owner = app.Staff(branch, Roles.Owner);
        var cashier = app.Staff(branch, Roles.Cashier);
        var stranger = app.Staff(app.Branch("Other"), Roles.Cashier);
        var browser = await app.SignedIn(owner);

        await browser.Visit(HttpMethod.Put, $"/users/{cashier.Id}", new { role = "pharmacist", password = (string?)null });
        Assert.Equal(["pharmacist"], app.Query(db => db.UserRoles.Where(r => r.ModelId == cashier.Id).Select(r => r.Role!.Name).ToList()));

        await browser.Visit(HttpMethod.Put, $"/users/{owner.Id}", new { role = "cashier" });
        Assert.Equal("You can’t remove your own owner role.", (await browser.Errors()).GetProperty("role").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await browser.Visit(HttpMethod.Put, $"/users/{stranger.Id}", new { role = "owner" })).StatusCode);
    }

    [Fact]
    public async Task Owner_creates_a_branch_and_switches_to_it()
    {
        using var app = new TestApp();
        var owner = app.Staff(app.Branch(), Roles.Owner);
        var browser = await app.SignedIn(owner);

        await browser.Post("/branches", new { name = "Klang", msic_code = "47731", state = "10" });
        var page = await browser.Page("/branches");
        Assert.Equal("Selangor", page.GetProperty("props").GetProperty("states").GetProperty("10").GetString());
        var klang = page.GetProperty("props").GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Klang");
        Assert.Equal(0, klang.GetProperty("users_count").GetInt32());
        var id = klang.GetProperty("id").GetInt64();

        var response = await browser.Post($"/branches/{id}/switch", new { });

        Assert.Equal("/dashboard", response.Headers.Location?.OriginalString);
        Assert.Equal(id, app.Query(db => db.Users.Single(u => u.Id == owner.Id).BranchId));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.Post("/branches/999/switch", new { })).StatusCode);
    }

    [Fact]
    public async Task Branch_needs_a_name_and_msic_code()
    {
        using var app = new TestApp();
        var browser = await app.SignedIn(app.Staff(app.Branch(), Roles.Owner));

        await browser.Post("/branches", new { name = "", state = "Selangor" });

        var errors = await browser.Errors();
        Assert.True(errors.TryGetProperty("name", out _));
        Assert.True(errors.TryGetProperty("msic_code", out _));
        Assert.True(errors.TryGetProperty("state", out _));
    }

    [Fact]
    public async Task Staff_update_their_profile_with_a_patch_override()
    {
        using var app = new TestApp();
        var branch = app.Branch();
        var other = app.Staff(branch, Roles.Owner);
        var cashier = app.Staff(branch, Roles.Cashier);
        var browser = await app.SignedIn(cashier);

        Assert.Equal("settings/Profile", (await browser.Page("/settings/profile")).GetProperty("component").GetString());
        await browser.Post("/settings/profile?_method=PATCH", new { name = "Ravi", email = other.Email });
        Assert.Equal("The email has already been taken.", (await browser.Errors()).GetProperty("email").GetString());

        var response = await browser.Post("/settings/profile?_method=PATCH", new { name = "Ravi", email = "ravi@pharmacy.test" });

        Assert.Equal("/settings/profile", response.Headers.Location?.OriginalString);
        var saved = app.Query(db => db.Users.Single(u => u.Id == cashier.Id));
        Assert.Equal(("Ravi", "ravi@pharmacy.test"), (saved.Name, saved.Email));
    }

    [Fact]
    public async Task Security_page_asks_for_the_password_first()
    {
        using var app = new TestApp();
        var browser = await app.SignedIn(app.Staff(app.Branch(), Roles.Cashier));

        Assert.Equal("/user/confirm-password", (await browser.Get("/settings/security", inertia: true)).Headers.Location?.OriginalString);
        await browser.Post("/user/confirm-password", new { password = "secret-password" });
        var props = (await browser.Page("/settings/security")).GetProperty("props");

        Assert.False(props.GetProperty("canManageTwoFactor").GetBoolean());
        Assert.False(props.GetProperty("canManagePasskeys").GetBoolean());
        Assert.Equal("minlength: 8;", props.GetProperty("passwordRules").GetString());
    }

    [Fact]
    public async Task Changing_the_password_keeps_this_session_signed_in()
    {
        using var app = new TestApp();
        var cashier = app.Staff(app.Branch(), Roles.Cashier);
        var browser = await app.SignedIn(cashier);
        var elsewhere = await app.SignedIn(cashier);

        await browser.Visit(HttpMethod.Put, "/settings/password", new { current_password = "wrong", password = "new-password", password_confirmation = "new-password" });
        Assert.Equal("The password is incorrect.", (await browser.Errors()).GetProperty("current_password").GetString());
        await browser.Visit(HttpMethod.Put, "/settings/password", new { current_password = "secret-password", password = "new-password", password_confirmation = "different" });
        Assert.True((await browser.Errors()).TryGetProperty("password", out _));

        await browser.Visit(HttpMethod.Put, "/settings/password", new { current_password = "secret-password", password = "new-password", password_confirmation = "new-password" });

        Assert.True(BCrypt.Net.BCrypt.Verify("new-password", app.Query(db => db.Users.Single(u => u.Id == cashier.Id).Password)));
        Assert.Equal(HttpStatusCode.OK, (await browser.Get("/dashboard", inertia: true)).StatusCode);
        Assert.Equal("/login", (await elsewhere.Get("/dashboard")).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Password_changes_are_limited_to_six_a_minute()
    {
        using var app = new TestApp();
        var browser = await app.SignedIn(app.Staff(app.Branch(), Roles.Cashier));
        var wrong = new { current_password = "wrong", password = "new-password", password_confirmation = "new-password" };

        for (var i = 0; i < 6; i++) Assert.NotEqual(HttpStatusCode.TooManyRequests, (await browser.Visit(HttpMethod.Put, "/settings/password", wrong)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.Visit(HttpMethod.Put, "/settings/password", wrong)).StatusCode);
    }

    [Fact]
    public async Task Passkey_sign_in_answers_with_a_json_error()
    {
        using var app = new TestApp();
        var client = app.CreateClient();

        var response = await client.GetAsync("/passkeys/login/options");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("Passkeys are not available.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }
}
