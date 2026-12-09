using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Pages;

namespace Pharmacy.Stock;

/// `pharmacy:stock-digest` (PHP `SendStockDigest` + `App\Mail\StockDigest`): each branch's stock expiring within 60
/// days and products at or below reorder level, mailed to its owners and pharmacists in their own language.
public static class StockDigest
{
    public sealed record Expiring(string product, string batch_no, DateOnly expiry_date, int qty);

    /// Runs on a scoped provider; returns the messages sent.
    public static async Task<List<MimeMessage>> Run(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<AppDb>();
        var horizon = services.GetRequiredService<Clock>().Today.AddDays(60);
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Pharmacy.StockDigest");
        var dashboard = (services.GetRequiredService<IConfiguration>()["App:Url"] ?? "http://localhost").TrimEnd('/') + Paths.Url("/dashboard");
        var sent = new List<MimeMessage>();

        foreach (var branch in await db.Branches.AsNoTracking().OrderBy(b => b.Id).ToListAsync(cancellationToken))
        {
            var expiring = (await db.StockLevels.AsNoTracking()
                .Where(l => l.BranchId == branch.Id && l.Qty > 0 && l.Batch!.ExpiryDate <= horizon)
                .OrderBy(l => l.Batch!.ExpiryDate)
                .Select(l => new { l.Qty, l.Batch!.BatchNo, l.Batch.ExpiryDate, l.Batch.Product!.Name, l.Batch.Product.Strength })
                .ToListAsync(cancellationToken))
                .Select(l => new Expiring($"{l.Name} {l.Strength}".Trim(), l.BatchNo, l.ExpiryDate, l.Qty))
                .ToList();
            var low = await Dashboard.LowStock(db, branch.Id, onlyWithReorderLevel: true).ToListAsync(cancellationToken);
            if (expiring.Count == 0 && low.Count == 0) continue;

            var recipients = await db.Users.AsNoTracking()
                .Where(u => u.BranchId == branch.Id && u.Roles.Any(r => r.Role!.Name == Roles.Owner || r.Role.Name == Roles.Pharmacist))
                .OrderBy(u => u.Id)
                .ToListAsync(cancellationToken);
            foreach (var user in recipients)
            {
                var message = Message(user.Locale, branch.Name, expiring, low, dashboard);
                message.To.Add(new MailboxAddress(user.Name, user.Email));
                await Mailer.Send(services, message, cancellationToken);
                sent.Add(message);
            }

            logger.LogInformation("{Branch}: {Expiring} expiring, {Low} low, sent to {Recipients}", branch.Name, expiring.Count, low.Count, recipients.Count);
        }
        return sent;
    }

    /// The `mail.stock-digest` markdown mail: the markdown as the text part, the same tables as HTML.
    static MimeMessage Message(string locale, string branch, List<Expiring> expiring, List<Dashboard.LowStockRow> low, string dashboard)
    {
        string T(string key, object? replace = null) => Locale.T(locale, key, replace);
        static string H(object? value) => WebUtility.HtmlEncode(Convert.ToString(value, CultureInfo.InvariantCulture)) ?? "";
        var text = new StringBuilder();
        var html = new StringBuilder();

        void Table(string heading, string[] columns, IEnumerable<object[]> rows)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n## {heading}\n\n| {string.Join(" | ", columns)} |\n|{string.Concat(columns.Select(_ => " --- |"))}\n");
            html.Append(CultureInfo.InvariantCulture, $"<h2>{H(heading)}</h2><table><tr>{string.Concat(columns.Select(c => $"<th>{H(c)}</th>"))}</tr>");
            foreach (var row in rows)
            {
                text.Append(CultureInfo.InvariantCulture, $"| {string.Join(" | ", row.Select(c => Convert.ToString(c, CultureInfo.InvariantCulture)))} |\n");
                html.Append(CultureInfo.InvariantCulture, $"<tr>{string.Concat(row.Select(c => $"<td>{H(c)}</td>"))}</tr>");
            }
            html.Append("</table>");
        }

        var title = T(":branch: stock to act on", new { branch });
        text.Append(CultureInfo.InvariantCulture, $"# {title}\n");
        html.Append(CultureInfo.InvariantCulture, $"<h1>{H(title)}</h1>");
        if (expiring.Count > 0)
            Table(T("Expiring within 60 days"), [T("Product"), T("Batch"), T("Expiry"), T("Qty")],
                expiring.Select(e => new object[] { e.product, e.batch_no, e.expiry_date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture), e.qty }));
        if (low.Count > 0)
            Table(T("At or below reorder level"), [T("Product"), T("On hand"), T("Reorder at")],
                low.Select(p => new object[] { p.name, p.on_hand, p.reorder_level }));
        text.Append(CultureInfo.InvariantCulture, $"\n{T("Open dashboard")}: {dashboard}\n");
        html.Append(CultureInfo.InvariantCulture, $"<p><a href=\"{H(dashboard)}\">{H(T("Open dashboard"))}</a></p>");

        return new MimeMessage
        {
            Subject = T(":branch: :expiring expiring, :low to reorder", new { branch, expiring = expiring.Count, low = low.Count }),
            Body = new BodyBuilder { TextBody = text.ToString(), HtmlBody = html.ToString() }.ToMessageBody(),
        };
    }
}

/// Laravel's scheduler for `pharmacy:stock-digest` `dailyAt('07:47')` (Asia/Kuala_Lumpur).
/// ponytail: runs in every app process; one Kestrel process per site today, move to a cron + CLI if that changes.
public sealed class StockDigestSchedule(IServiceProvider services, IHostEnvironment environment, TimeProvider time, ILogger<StockDigestSchedule> logger) : BackgroundService
{
    static readonly TimeSpan At = new(7, 47, 0);

    /// How long from `utcNow` until the next 07:47 local time.
    public static TimeSpan UntilNext(DateTimeOffset utcNow)
    {
        var local = TimeZoneInfo.ConvertTime(utcNow, Clock.Zone).DateTime;
        var next = local.Date + At;
        if (next <= local) next = next.AddDays(1);
        return Clock.ToUtc(next) - utcNow.UtcDateTime;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing")) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(UntilNext(time.GetUtcNow()), time, stoppingToken);
            try
            {
                using var scope = services.CreateScope();
                await StockDigest.Run(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "Stock digest failed");
            }
        }
    }
}
