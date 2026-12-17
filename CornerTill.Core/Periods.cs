using System.Globalization;

namespace CornerTill.Core;

public enum PeriodKind { Day, Week, Month, Year }

/// <summary>One day, week (Monday first), month or year.</summary>
public record Period(PeriodKind Kind, DateTime From)
{
    public static Period Of(PeriodKind kind, DateTime day) => new(kind, kind switch
    {
        PeriodKind.Day => day.Date, PeriodKind.Week => day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        PeriodKind.Month => new(day.Year, day.Month, 1), _ => new(day.Year, 1, 1),
    });

    public Period Step(int by) => Of(Kind, Kind switch
    {
        PeriodKind.Day => From.AddDays(by), PeriodKind.Week => From.AddDays(7 * by), PeriodKind.Month => From.AddMonths(by), _ => From.AddYears(by),
    });

    public DateTime Until => Step(1).From;
    public DateTime To => Until.AddDays(-1);
    public bool Holds(DateTime t) => t >= From && t < Until;

    public string Name(DateTime now) => (Kind, Holds(now), Step(1).Holds(now)) switch
    {
        (PeriodKind.Day, true, _) => "Today", (PeriodKind.Day, _, true) => "Yesterday", (PeriodKind.Week, true, _) => "This week", (PeriodKind.Week, _, true) => "Last week",
        (PeriodKind.Month, true, _) => "This month", (PeriodKind.Month, _, true) => "Last month", (PeriodKind.Year, true, _) => "This year", (PeriodKind.Year, _, true) => "Last year", _ => Dates,
    };

    public string Dates => Kind switch
    {
        PeriodKind.Day => From.ToString("ddd dd-MM-yyyy", CultureInfo.InvariantCulture), PeriodKind.Week => $"{From:dd-MM-yyyy} to {To:dd-MM-yyyy}",
        PeriodKind.Month => From.ToString("MMMM yyyy", CultureInfo.InvariantCulture), _ => From.Year.ToString(),
    };

    public string BeforeName => Kind switch { PeriodKind.Day => "the day before", PeriodKind.Week => "the week before", PeriodKind.Month => "the month before", _ => "the year before" };
}

/// <summary>One column of the chart: this period and the one before it.</summary>
public record SalesPoint(string Name, long Now, long Before);

/// <summary>One row of "week by week" and the like.</summary>
public record PeriodRow(Period Period, int Bills, long Sales, long Returned, long Earned)
{
    public long Net => Sales - Returned;
}

public sealed partial class Shop
{
    /// <summary>Sales less returns between two moments, and how many bills.</summary>
    public (long Net, int Bills) SalesBetween(DateTime from, DateTime until) => _db.Query(
        "SELECT COALESCE(SUM(CASE WHEN is_refund = 1 THEN -total ELSE total END), 0) AS n, COALESCE(SUM(CASE WHEN is_refund = 0 THEN 1 ELSE 0 END), 0) AS b FROM document WHERE created_at >= $1 AND created_at < $2",
        r => (r.Long("n"), r.Int("b")), from, until).First();

    /// <summary>The period before, up to the same point: a Wednesday noon is compared with last week until Wednesday noon.</summary>
    public (long Net, int Bills) SalesBefore(Period p)
    {
        var before = p.Step(-1);
        var until = p.Holds(Now) ? before.From + (Now - p.From) : before.Until;
        return SalesBetween(before.From, until < before.Until ? until : before.Until);
    }

    /// <summary>By hour, day or month, whichever suits the period.</summary>
    public List<SalesPoint> SalesPoints(Period p)
    {
        var before = p.Step(-1);
        Dictionary<string, long> Read(Period x) => (p.Kind == PeriodKind.Day ? ByHour(x.From, x.To) : p.Kind == PeriodKind.Year ? ByMonth(x.From.Year) : ByDay(x.From, x.To)).ToDictionary(a => a.Name, a => a.Amount);
        var (now, old) = (Read(p), Read(before));
        long At(Dictionary<string, long> d, string key) => d.GetValueOrDefault(key);
        switch (p.Kind)
        {
            case PeriodKind.Day:
                var hours = now.Keys.Concat(old.Keys).Select(int.Parse).ToList();
                var (a, b) = hours.Count == 0 ? (8, 22) : (Math.Min(8, hours.Min()), Math.Max(22, hours.Max()));
                return Enumerable.Range(a, b - a + 1).Select(h => new SalesPoint($"{h:00}:00", At(now, $"{h:00}"), At(old, $"{h:00}"))).ToList();
            case PeriodKind.Year:
                return Enumerable.Range(1, 12).Select(m => new SalesPoint(new DateTime(2000, m, 1).ToString("MMM", CultureInfo.InvariantCulture), At(now, $"{m:00}"), At(old, $"{m:00}"))).ToList();
            default:
                return Enumerable.Range(0, (p.Until - p.From).Days).Select(n => (Day: p.From.AddDays(n), Old: before.From.AddDays(n))).Select(x => new SalesPoint(
                    p.Kind == PeriodKind.Week ? x.Day.ToString("ddd", CultureInfo.InvariantCulture) : x.Day.Day.ToString(), At(now, $"{x.Day:yyyy-MM-dd}"), before.Holds(x.Old) ? At(old, $"{x.Old:yyyy-MM-dd}") : 0)).ToList();
        }
    }

    public DateTime FirstSale => _db.Query("SELECT MIN(created_at) AS t FROM document HAVING MIN(created_at) IS NOT NULL", r => r.Time("t")).DefaultIfEmpty(Now).First();

    /// <summary>One row for each day, week, month or year that had a bill, newest first.</summary>
    public List<PeriodRow> PeriodRows(PeriodKind kind, DateTime from, DateTime to)
    {
        var earned = ProfitByDay(from, to).ToDictionary(x => x.Name, x => x.Earned);
        return CustomersByDay(from, to).GroupBy(d => Period.Of(kind, d.Day)).OrderByDescending(g => g.Key.From)
            .Select(g => new PeriodRow(g.Key, g.Sum(d => d.Bills), g.Sum(d => d.Sales), g.Sum(d => d.RefundTotal), g.Sum(d => earned.GetValueOrDefault($"{d.Day:yyyy-MM-dd}")))).ToList();
    }
}
