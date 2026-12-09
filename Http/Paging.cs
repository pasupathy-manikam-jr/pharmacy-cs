using System.Linq.Expressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Pharmacy.Http;

/// `App\Support\PerPage`: rows per page from `?per_page=`, anything else falls back to the default.
public static class PerPage
{
    public static readonly int[] Options = [10, 20, 50, 100];
    public const int Default = 20;

    public static int Get(HttpContext context) =>
        int.TryParse(context.Request.Query["per_page"], out var value) && Options.Contains(value) ? value : Default;
}

/// `App\Support\Sort`: `?sort=key&dir=asc|desc` over whitelisted keys only, plus a tie-breaker in the same direction.
public static class Sort
{
    public sealed record State(string sort, string dir);

    public static (IQueryable<T> Query, State State) Apply<T>(HttpContext context, IQueryable<T> query,
        Dictionary<string, Expression<Func<T, object?>>> columns, string defaultKey, string defaultDir = "asc",
        Expression<Func<T, object?>>? tieBreaker = null)
    {
        var key = context.Request.Query["sort"].ToString();
        var dir = context.Request.Query["dir"] == "desc" ? "desc" : "asc";
        if (!columns.ContainsKey(key))
        {
            key = defaultKey;
            dir = defaultDir;
        }
        var ordered = dir == "desc" ? query.OrderByDescending(columns[key]) : query.OrderBy(columns[key]);
        if (tieBreaker is not null) ordered = dir == "desc" ? ordered.ThenByDescending(tieBreaker) : ordered.ThenBy(tieBreaker);
        return (ordered, new State(key, dir));
    }
}

/// Laravel's LengthAwarePaginator as JSON (`->paginate()->withQueryString()`), with root-relative page URLs.
public static class Paginator
{
    public static Task<Dictionary<string, object?>> Paginate<T>(HttpContext context, IQueryable<T> query, Func<T, object?>? map = null) =>
        Paginate(context, query, rows => Task.FromResult(rows.Select(r => map is null ? r : map(r)).ToList()));

    /// `map` turns a page of rows into what the page shows, with one query per relation rather than per row.
    public static async Task<Dictionary<string, object?>> Paginate<T>(HttpContext context, IQueryable<T> query, Func<List<T>, Task<List<object?>>> map)
    {
        var perPage = PerPage.Get(context);
        var page = int.TryParse(context.Request.Query["page"], out var p) && p > 0 ? p : 1;
        // A huge ?page= is an empty page, as Laravel answers, not an overflowing Skip.
        page = Math.Min(page, int.MaxValue / perPage);
        var total = await query.CountAsync();
        var rows = await query.Skip((page - 1) * perPage).Take(perPage).ToListAsync();
        return Shape(context, await map(rows), total, page, perPage);
    }

    public static Dictionary<string, object?> Shape(HttpContext context, IReadOnlyList<object?> data, int total, int page, int perPage)
    {
        var last = Math.Max(1, (int)Math.Ceiling(total / (double)perPage));
        string Url(int n)
        {
            var query = QueryHelpers.ParseQuery(context.Request.QueryString.Value).ToDictionary(q => q.Key, q => q.Value.ToString());
            query["page"] = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return QueryHelpers.AddQueryString($"{context.Request.PathBase}{context.Request.Path}", query!);
        }

        var links = new List<object> { new { url = page > 1 ? Url(page - 1) : null, label = "&laquo; Previous", active = false } };
        foreach (var n in Window(page, last))
            links.Add(n is { } number ? new { url = (string?)Url(number), label = number.ToString(System.Globalization.CultureInfo.InvariantCulture), active = number == page } : new { url = (string?)null, label = "...", active = false });
        links.Add(new { url = page < last ? Url(page + 1) : null, label = "Next &raquo;", active = false });

        var from = data.Count == 0 ? (int?)null : (page - 1) * perPage + 1;
        return new()
        {
            ["current_page"] = page,
            ["data"] = data,
            ["first_page_url"] = Url(1),
            ["from"] = from,
            ["last_page"] = last,
            ["last_page_url"] = Url(last),
            ["links"] = links,
            ["next_page_url"] = page < last ? Url(page + 1) : null,
            ["path"] = $"{context.Request.PathBase}{context.Request.Path}",
            ["per_page"] = perPage,
            ["prev_page_url"] = page > 1 ? Url(page - 1) : null,
            ["to"] = from is null ? null : from + data.Count - 1,
            ["total"] = total,
        };
    }

    /// Laravel's UrlWindow with three links on each side: page numbers, null for a "..." gap.
    public static List<int?> Window(int page, int last)
    {
        const int window = 6;
        IEnumerable<int?> Range(int from, int to) => Enumerable.Range(from, Math.Max(0, to - from + 1)).Select(n => (int?)n);
        if (last < window + 8) return [.. Range(1, last)];
        if (page <= window) return [.. Range(1, window + 2), null, .. Range(last - 1, last)];
        if (page > last - window) return [.. Range(1, 2), null, .. Range(last - (window + 2), last)];
        return [.. Range(1, 2), null, .. Range(page - 3, page + 3), null, .. Range(last - 1, last)];
    }
}
