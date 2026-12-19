using Microsoft.AspNetCore.Mvc.Rendering;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Admin.Models;

/// <summary>One row of سجل الإشعارات.</summary>
public class NotificationLogRow
{
    public Guid Id { get; set; }
    public DateTime At { get; set; }
    public Guid? UserId { get; set; }
    public string Recipient { get; set; } = "—";
    public string Sender { get; set; } = "—";
    public string? Kind { get; set; }
    public string Category { get; set; } = NotificationLabels.CatOther;
    public string KindText { get; set; } = string.Empty;
    /// <summary>For employee requests: إجازة / إذن / مأمورية (when the request still exists).</summary>
    public string? RequestType { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Message { get; set; }
    public NotificationLevel Level { get; set; }
    public bool IsRead { get; set; }
    public bool IsMine { get; set; }
    public bool CanOpen { get; set; }
}

public sealed record NotificationCount(string Label, int Total, int Unread);

public class NotificationLogVm
{
    public List<NotificationLogRow> Rows { get; set; } = new();
    public bool Truncated { get; set; }
    public bool SeesAll { get; set; }

    // Filters
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? UserId { get; set; }
    public string? Category { get; set; }
    public string? Kind { get; set; }
    public NotificationLevel? Level { get; set; }
    public string? Read { get; set; }
    public string? Q { get; set; }

    public List<SelectListItem> Users { get; set; } = new();

    // Summary cards (the period + recipient; not narrowed by the other filters)
    public int Total { get; set; }
    public int Unread { get; set; }
    public int Tasks { get; set; }
    public int Requests { get; set; }
    public int Urgent { get; set; }
    public int Recipients { get; set; }
    public int Today { get; set; }
    /// <summary>My own unread, whatever the filters (for «تعليم الكل كمقروء»).</summary>
    public int MyUnread { get; set; }
    public List<NotificationCount> ByKind { get; set; } = new();
    public List<NotificationCount> ByUser { get; set; } = new();

    public int ReadPercent => Total == 0 ? 0 : (int)Math.Round((Total - Unread) * 100.0 / Total);
}

/// <summary>Arabic labels for <see cref="RealState.Application.Entities.NotificationKinds"/> and levels.</summary>
public static class NotificationLabels
{
    public const string CatTasks = "tasks";
    public const string CatRequests = "requests";
    public const string CatOther = "other";

    public static readonly (string Kind, string Text)[] Kinds =
    {
        ("task.assigned", "إسناد مهمة"),
        ("task.status_changed", "تغيير حالة مهمة"),
        ("task.log_added", "ملاحظة على مهمة"),
        ("task.updated", "تعديل مهمة"),
        ("hr_request.created", "طلب جديد"),
        ("hr_request.updated", "تعديل طلب"),
        ("hr_request.status_changed", "قبول / رفض طلب"),
        ("hr_request.deleted", "حذف طلب"),
    };

    public static string Category(string? kind) =>
        kind is null ? CatOther
        : kind.StartsWith("task.", StringComparison.Ordinal) ? CatTasks
        : kind.StartsWith("hr_request.", StringComparison.Ordinal) ? CatRequests
        : CatOther;

    public static string CategoryAr(string cat) => cat switch
    {
        CatTasks => "المهام",
        CatRequests => "طلبات الموظفين",
        _ => "عام",
    };

    public static string KindAr(string? kind) =>
        Kinds.FirstOrDefault(k => k.Kind == kind).Text ?? (string.IsNullOrEmpty(kind) ? "عام" : kind);

    public static string LevelAr(NotificationLevel l) => l switch
    {
        NotificationLevel.Urgent => "عاجل",
        NotificationLevel.Warning => "تنبيه",
        _ => "عادي",
    };

    public static string LevelCss(NotificationLevel l) => l switch
    {
        NotificationLevel.Urgent => "state-off",
        NotificationLevel.Warning => "state-warn",
        _ => "",
    };

    public static List<SelectListItem> CategoryOptions() => new[] { CatTasks, CatRequests, CatOther }
        .Select(c => new SelectListItem(CategoryAr(c), c)).ToList();

    public static List<SelectListItem> KindOptions() => Kinds.Select(k => new SelectListItem(k.Text, k.Kind)).ToList();

    public static List<SelectListItem> LevelOptions() => Enum.GetValues<NotificationLevel>()
        .Select(l => new SelectListItem(LevelAr(l), ((int)l).ToString())).ToList();

    public static List<SelectListItem> ReadOptions() => new()
    {
        new SelectListItem("غير مقروءة", "unread"),
        new SelectListItem("مقروءة", "read"),
    };
}
