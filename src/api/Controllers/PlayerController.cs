using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Route("player")]
public sealed class PlayerController : ControllerBase
{
    readonly QueryService queries;
    public PlayerController(QueryService queries) => this.queries = queries;

    [HttpGet]
    public Task<IActionResult> Get() => Execute(() => Task.FromResult(Request.Query["id"].ToString()));

    [HttpPost]
    public Task<IActionResult> Post() => Execute(ReadBodyAsync);

    async Task<IActionResult> Execute(Func<Task<string>> readId)
    {
        string raw = await readId();
        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out long playerId) ||
            playerId <= 0 || raw.Length > 19)
            throw new ArgumentException("Missing or invalid player UID.");
        if (!queries.TryAdmit())
        {
            Response.Headers.RetryAfter = "1";
            return StatusCode(429, new { error = "rate_limited" });
        }
        try { return new JsonResult(await queries.QueryPlayerAsync(playerId, HttpContext.RequestAborted)); }
        catch (QueryBusyException)
        {
            Response.Headers.RetryAfter = "2";
            return StatusCode(503, new { error = "query_busy" });
        }
    }

    async Task<string> ReadBodyAsync()
    {
        using var document = await JsonDocument.ParseAsync(Request.Body, new JsonDocumentOptions { MaxDepth = 4 }, HttpContext.RequestAborted);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Object required");
        var props = document.RootElement.EnumerateObject().ToArray();
        if (props.Length != 1 || props[0].Name != "playerId" || props[0].Value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Invalid request");
        return props[0].Value.GetString() ?? "";
    }
}
