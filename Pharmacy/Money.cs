namespace Pharmacy.Stock;

public static class Money
{
    /// Split `total` across `weights` in proportion, the rounding remainder landing on the last share, so the shares
    /// sum exactly (PHP `EInvoiceBuilder::allocate`).
    public static List<long> Allocate(long total, IReadOnlyList<long> weights)
    {
        var sum = weights.Sum();
        if (sum == 0 || total == 0) return [.. weights.Select(_ => 0L)];
        var shares = new List<long>(weights.Count);
        long given = 0, running = 0;
        foreach (var weight in weights)
        {
            running += weight;
            var upTo = (long)((Int128)total * running / sum);
            shares.Add(upTo - given);
            given = upTo;
        }
        return shares;
    }

    /// Sales tax on a line in sen, rounded half up: price × qty × rate (basis points).
    public static long LineTax(long priceSen, int qty, int rateBp) => (priceSen * qty * rateBp + 5000) / 10000;
}
