using System.Text;
using Microsoft.AspNetCore.Mvc;
using Spectator.Shared.Analytics;

namespace Spectator.Admin.Api.Controllers;

[ApiController]
[Route("api/admin/analytics")]
[Tags("Admin Analytics")]
public sealed class AdminAnalyticsController(AnalyticsStore analytics) : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType<AnalyticsOverviewDto>(StatusCodes.Status200OK)]
    public ActionResult<AnalyticsOverviewDto> Overview([FromQuery] string range = "24h") =>
        Ok(analytics.GetOverview(range));

    [HttpGet("requests")]
    [ProducesResponseType<AnalyticsRequestPage>(StatusCodes.Status200OK)]
    public ActionResult<AnalyticsRequestPage> Requests(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        [FromQuery] string? kind = null,
        [FromQuery] string? excludeKind = null,
        [FromQuery] string? resultCategory = null,
        [FromQuery] string? status = null,
        [FromQuery] string? ip = null,
        [FromQuery] string? watchCode = null,
        [FromQuery] string? client = null,
        [FromQuery] string? version = null,
        [FromQuery] string? pathContains = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25)
    {
        var filter = new AnalyticsFilter(fromUtc, toUtc, kind, excludeKind, resultCategory, status, ip, watchCode, client, version, pathContains, search);
        return Ok(analytics.QueryRequests(filter, page, pageSize));
    }

    [HttpGet("requests/{id:long}")]
    [ProducesResponseType<AnalyticsRequestItem>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<AnalyticsRequestItem> RequestDetail(long id)
    {
        var item = analytics.GetRequestById(id);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpGet("requests/export")]
    public IActionResult ExportCsv(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        [FromQuery] string? kind = null,
        [FromQuery] string? excludeKind = null,
        [FromQuery] string? resultCategory = null,
        [FromQuery] string? status = null,
        [FromQuery] string? ip = null,
        [FromQuery] string? watchCode = null,
        [FromQuery] string? client = null,
        [FromQuery] string? version = null,
        [FromQuery] string? pathContains = null,
        [FromQuery] string? search = null)
    {
        var filter = new AnalyticsFilter(fromUtc, toUtc, kind, excludeKind, resultCategory, status, ip, watchCode, client, version, pathContains, search);
        var csv = analytics.ExportCsv(filter);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"spectator-requests-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
    }
}
