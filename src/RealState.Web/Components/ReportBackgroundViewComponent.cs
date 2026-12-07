using Microsoft.AspNetCore.Mvc;
using RealState.Web.Services.Reports;

namespace RealState.Web.Components;

public class ReportBackgroundVm
{
    public bool Show { get; set; }
    public string Part { get; set; } = "open";   // "open" (before content) or "close" (after content)
    /// <summary>Header / footer bands of the letterhead, measured from the template.</summary>
    public ReportSafeArea SafeArea { get; set; } = ReportSafeArea.Default;
}

/// <summary>
/// Wraps a printed report in the tenant's letterhead: a full-page background image plus a table frame
/// whose repeating thead/tfoot reserve the header/footer safe-area on every page. Invoked twice per
/// report — part="open" right after &lt;body&gt;, part="close" right before &lt;/body&gt;. Renders
/// nothing when the tenant has no active template.
/// </summary>
public class ReportBackgroundViewComponent : ViewComponent
{
    private readonly IReportTemplateService _svc;

    public ReportBackgroundViewComponent(IReportTemplateService svc) => _svc = svc;

    public async Task<IViewComponentResult> InvokeAsync(string part = "open")
    {
        var show = await _svc.HasActiveAsync();
        return View(new ReportBackgroundVm
        {
            Show = show,
            Part = part == "close" ? "close" : "open",
            SafeArea = show && part != "close" ? await _svc.GetSafeAreaAsync() : ReportSafeArea.Default
        });
    }
}
