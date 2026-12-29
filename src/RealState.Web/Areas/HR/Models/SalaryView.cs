using System.Globalization;
using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Hr.Models;

/// <summary>How the salary lines are grouped (the page, the prints and Excel).</summary>
public enum SalaryGrouping
{
    None = 0,        // بدون تجميع
    Department = 1,  // حسب القسم
    Branch = 2,      // حسب المواقع والفروع
}

/// <summary>A block of the grouped lines (one department / one الموقع).</summary>
public sealed record SalaryGroup(string Name, List<SalarySheetLine> Lines);

/// <summary>
/// How salary lines are shown — the same for the page, its prints and its Excel, all arranged here on the server. In this order:
/// <list type="number">
/// <item>filters (<see cref="Department"/> / <see cref="Branch"/>, by the names saved on the sheet) choose the employees — every count,
/// subtotal and total is of these only;</item>
/// <item>grouping splits them into blocks, each with its subtotal: blocks by name, «بدون …» last;</item>
/// <item>sorting orders the employees inside each block (the whole list when not grouped), equal ones by code. Sorting by the grouped
/// column itself orders the blocks, so تنازلي reverses them. Empty values go last either way.</item>
/// </list>
/// </summary>
public sealed record SalaryView(SalaryGrouping Grouping, string Column, bool Desc, string? Department = null, string? Branch = null)
{
    public const string NoDepartment = "بدون قسم";
    public const string NoBranch = "بدون موقع";
    /// <summary>The filter value of the employees without a department / الموقع.</summary>
    public const string EmptyValue = "__none";

    public const string ByCode = "الكود";
    private const string ByName = "الاسم", ByDepartment = "القسم", ByBranch = "الموقع", ByBoth = "الموقع + القسم",
        ByPaid = "المصروف", ByRemaining = "المتبقي", ByState = "الحالة";

    /// <summary>«الترتيب» choices while adding a month (nothing is paid yet).</summary>
    public static readonly string[] BuildColumns =
        { ByCode, ByName, ByDepartment, ByBranch, ByBoth, "الراتب الأساسي", "الحوافز والعمولات", "إضافات", "استقطاعات", "سداد سلفة", "الراتب المستحق" };
    /// <summary>«الترتيب» choices of a saved sheet.</summary>
    public static readonly string[] SheetColumns = BuildColumns.Concat(new[] { ByPaid, ByRemaining, ByState }).ToArray();

    public static SalaryView Parse(string? group, string? sortBy, string? sortDir, string[] columns, string? department = null, string? branch = null)
    {
        var grouping = group?.ToLowerInvariant() switch
        {
            "dept" => SalaryGrouping.Department,
            "branch" => SalaryGrouping.Branch,
            _ => SalaryGrouping.None
        };
        var column = (sortBy ?? "").Trim();
        return new(grouping, columns.Contains(column) ? column : ByCode, string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase),
            string.IsNullOrWhiteSpace(department) ? null : department, string.IsNullOrWhiteSpace(branch) ? null : branch);
    }

    public bool IsGrouped => Grouping != SalaryGrouping.None;
    public bool IsFiltered => Department is not null || Branch is not null;

    // ---------- query values ----------
    public string? GroupValue => Grouping switch { SalaryGrouping.Department => "dept", SalaryGrouping.Branch => "branch", _ => null };
    public string DirValue => Desc ? "desc" : "asc";
    public static List<SelectListItem> GroupOptions() => new()
    {
        new("حسب القسم", "dept"),
        new("حسب المواقع والفروع", "branch")
    };

    /// <summary>The departments / المواقع found on the lines, by name, «بدون …» last.</summary>
    public static List<SelectListItem> DepartmentOptions(IEnumerable<SalarySheetLine> lines) => Options(lines.Select(l => l.Department), NoDepartment);
    public static List<SelectListItem> BranchOptions(IEnumerable<SalarySheetLine> lines) => Options(lines.Select(l => l.Branch), NoBranch);
    private static List<SelectListItem> Options(IEnumerable<string?> names, string none) =>
        names.Select(n => string.IsNullOrEmpty(n) ? null : n).Distinct().OrderBy(n => n is null).ThenBy(n => n, Text)
            .Select(n => new SelectListItem(n ?? none, n ?? EmptyValue)).ToList();

    // ---------- labels ----------
    /// <summary>The group heading's word: «قسم» / «الموقع».</summary>
    public string GroupWord => Grouping == SalaryGrouping.Branch ? "الموقع" : "قسم";
    public string? FilterLabel => !IsFiltered ? null : string.Join(" · ", new[]
    {
        Department is null ? null : "القسم: " + (Department == EmptyValue ? NoDepartment : Department),
        Branch is null ? null : "الموقع: " + (Branch == EmptyValue ? NoBranch : Branch)
    }.Where(s => s is not null));
    /// <summary>The prints' sub-title: filters, grouping, sorting.</summary>
    public string Label => string.Join(" · ", new[]
    {
        FilterLabel,
        Grouping switch { SalaryGrouping.Department => "مجمّع حسب القسم", SalaryGrouping.Branch => "مجمّع حسب المواقع والفروع", _ => null },
        $"مرتب حسب {Column} ({(Desc ? "تنازلي" : "تصاعدي")})"
    }.Where(s => s is not null));

    // ---------- arranging ----------
    public bool Matches(SalarySheetLine l) => Matches(l.Department, Department) && Matches(l.Branch, Branch);
    private static bool Matches(string? name, string? wanted) =>
        wanted is null || (wanted == EmptyValue ? string.IsNullOrEmpty(name) : name == wanted);

    /// <summary>The filtered lines in the shown order (the lines of a group together). <paramref name="paid"/>: paid so far per line.</summary>
    public List<SalarySheetLine> Arrange(IEnumerable<SalarySheetLine> lines, IReadOnlyDictionary<Guid, decimal>? paid = null)
    {
        SalaryPayments.LineDue Due(SalarySheetLine l) => new(l, paid?.GetValueOrDefault(l.Id) ?? 0);
        // Stable sorts, least important key first.
        var list = lines.Where(Matches).OrderBy(l => l.EmployeeCode, Text).ThenBy(l => l.EmployeeName, Text).AsEnumerable();
        list = Column switch
        {
            ByName => By(list, l => l.EmployeeName, Desc),
            ByDepartment => By(list, l => l.Department, Desc),
            ByBranch => By(list, l => l.Branch, Desc),
            ByBoth => By(By(list, l => l.Department, Desc), l => l.Branch, Desc),
            "الراتب الأساسي" => By(list, l => l.BasicSalary),
            "الحوافز والعمولات" => By(list, l => l.Incentives),
            "إضافات" => By(list, l => l.Additions),
            "استقطاعات" => By(list, l => l.Deductions),
            "سداد سلفة" => By(list, l => l.AdvanceRepayment),
            "الراتب المستحق" => By(list, l => l.NetSalary),
            ByPaid => By(list, l => Due(l).Paid),
            ByRemaining => By(list, l => Due(l).Remaining),
            ByState => By(list, l => Due(l).State switch { DisbursementStatus.NotDisbursed => 0, DisbursementStatus.PartiallyDisbursed => 1, _ => 2 }),
            _ => By(list, l => l.EmployeeCode, Desc)
        };
        if (Grouping == SalaryGrouping.Department) list = By(list, l => l.Department, Desc && Column is (ByDepartment or ByBoth));
        if (Grouping == SalaryGrouping.Branch) list = By(list, l => l.Branch, Desc && Column is (ByBranch or ByBoth));
        return list.ToList();
    }

    /// <summary>The blocks of already arranged lines, in their order.</summary>
    public List<SalaryGroup> Groups(IEnumerable<SalarySheetLine> arranged)
    {
        var branch = Grouping == SalaryGrouping.Branch;
        return arranged.GroupBy(l => branch ? l.Branch : l.Department)
            .Select(g => new SalaryGroup(string.IsNullOrEmpty(g.Key) ? (branch ? NoBranch : NoDepartment) : g.Key, g.ToList())).ToList();
    }

    private static IEnumerable<SalarySheetLine> By(IEnumerable<SalarySheetLine> lines, Func<SalarySheetLine, string?> key, bool desc)
    {
        var emptyLast = lines.OrderBy(l => string.IsNullOrEmpty(key(l)));
        return desc ? emptyLast.ThenByDescending(key, Text) : emptyLast.ThenBy(key, Text);
    }
    private IEnumerable<SalarySheetLine> By(IEnumerable<SalarySheetLine> lines, Func<SalarySheetLine, decimal> key) =>
        Desc ? lines.OrderByDescending(key) : lines.OrderBy(key);

    /// <summary>Arabic text order with the numbers inside compared as numbers (كود 9 before 10).</summary>
    private static readonly IComparer<string?> Text = new NaturalComparer();

    private sealed class NaturalComparer : IComparer<string?>
    {
        private static readonly CompareInfo Ar = CultureInfo.GetCultureInfo("ar").CompareInfo;

        public int Compare(string? x, string? y)
        {
            x ??= ""; y ??= "";
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                var a = Run(x, ref i); var b = Run(y, ref j);
                int d;
                if (char.IsAsciiDigit(a[0]) && char.IsAsciiDigit(b[0]))
                {
                    var (n, m) = (a.TrimStart('0'), b.TrimStart('0'));
                    d = n.Length != m.Length ? n.Length - m.Length : string.CompareOrdinal(n, m);
                }
                else d = Ar.Compare(a, b, CompareOptions.IgnoreCase);
                if (d != 0) return d;
            }
            var rest = (x.Length - i) - (y.Length - j);
            return rest != 0 ? rest : string.CompareOrdinal(x, y);
        }

        /// <summary>The digits, or the text up to the next digit, from <paramref name="i"/>.</summary>
        private static string Run(string s, ref int i)
        {
            var start = i;
            var digit = char.IsAsciiDigit(s[i]);
            while (i < s.Length && char.IsAsciiDigit(s[i]) == digit) i++;
            return s[start..i];
        }
    }
}

/// <summary>The view's query parameters, as the filter bar and the print / Excel links post them.</summary>
public class SalaryViewQuery
{
    public string? Department { get; set; }
    public string? Branch { get; set; }
    public string? Group { get; set; }
    public string? SortBy { get; set; }
    public string? SortDir { get; set; }
}
