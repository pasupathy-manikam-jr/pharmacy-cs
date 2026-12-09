using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `ShiftController`: open a drawer with a float, close it against the counted cash.
public static class Shifts
{
    public sealed record CashSummaryRow(long @float, long sales, long refunds, long payments, long expected);

    /// Cash that should be in the drawer: float + cash sales − cash refunds + cash account payments.
    public static async Task<CashSummaryRow> CashSummary(AppDb db, Shift shift)
    {
        var sales = await db.Sales.Where(s => s.ShiftId == shift.Id && s.PaymentMethod == "cash").SumAsync(s => (long?)s.TotalSen) ?? 0;
        var refunds = await (from r in db.Refunds
                             join s in db.Sales on r.SaleId equals s.Id
                             where r.ShiftId == shift.Id && s.PaymentMethod == "cash"
                             select (long?)r.AmountSen).SumAsync() ?? 0;
        var payments = await db.CustomerPayments.Where(p => p.ShiftId == shift.Id && p.Method == "cash").SumAsync(p => (long?)p.AmountSen) ?? 0;
        return new(shift.OpeningFloatSen, sales, refunds, payments, shift.OpeningFloatSen + sales - refunds + payments);
    }

    sealed class HistoryRow
    {
        public required Shift Shift { get; init; }
        public required string Staff { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db, Ledger ledger)
    {
        var user = context.Staff();
        var current = await ledger.OpenShift(user);
        var query = from s in db.Shifts.AsNoTracking()
                    join u in db.Users on s.UserId equals u.Id
                    where s.BranchId == user.BranchId && s.ClosedAt != null && (user.IsPharmacist || s.UserId == user.Id)
                    select new HistoryRow { Shift = s, Staff = u.Name };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["opened_at"] = r => r.Shift.OpenedAt,
            ["closed_at"] = r => r.Shift.ClosedAt,
            ["staff"] = r => r.Staff,
            ["expected"] = r => r.Shift.ExpectedCashSen,
            ["counted"] = r => r.Shift.CountedCashSen,
            ["variance"] = r => r.Shift.CountedCashSen - r.Shift.ExpectedCashSen,
        }, "opened_at", "desc", r => r.Shift.Id);

        return Inertia.Render("shifts/Index", new()
        {
            ["current"] = current is null ? null : Props.Row(current, ("summary", await CashSummary(db, current))),
            ["sort"] = sort,
            ["history"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Shift, ("user", new Common.UserRef(r.Shift.UserId, r.Staff)))),
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Clock clock, Ledger ledger)
    {
        var user = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var opening = v.Integer("opening_float_sen", required: true, min: 0);
        v.Check();
        if (await ledger.OpenShift(user) is not null) throw new InvalidException("opening_float_sen", context.T("You already have an open shift."));

        db.Shifts.Add(new Shift { BranchId = user.BranchId(), UserId = user.Id, OpeningFloatSen = opening!.Value, OpenedAt = clock.Now });
        await db.SaveChangesAsync();
        context.Success("Shift opened.");
        return Inertia.RedirectBack(context);
    }

    public static async Task<IResult> Close(HttpContext context, AppDb db, Clock clock, Ledger ledger, Audit audit)
    {
        var user = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var counted = v.Integer("counted_cash_sen", required: true, min: 0);
        var note = v.Text("note");
        v.Check();
        var shift = await ledger.OpenShift(user) ?? throw new InvalidException("counted_cash_sen", context.T("You have no open shift."));

        var expected = (await CashSummary(db, shift)).expected;
        shift.ClosedAt = clock.Now;
        shift.ExpectedCashSen = expected;
        shift.CountedCashSen = counted;
        shift.Note = note;
        audit.Record(user, "shift.closed", Shift.MorphType, shift.Id, new Dictionary<string, object?>
        {
            ["expected_sen"] = expected,
            ["counted_sen"] = counted,
            ["variance_sen"] = counted - expected,
        });
        await db.SaveChangesAsync();
        context.Success("Shift closed.");
        return Results.Redirect("/shifts");
    }
}
