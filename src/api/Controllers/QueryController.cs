using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Route("query")]
public sealed class QueryController : ControllerBase
{
    readonly QueryService queries;
    public QueryController(QueryService queries) => this.queries = queries;

    [HttpGet]
    public Task<IActionResult> Get() => Execute(() => Task.FromResult(Request.Query["id"].ToString()));

    [HttpPost]
    public Task<IActionResult> Post() => Execute(ReadBodyAsync);

    async Task<IActionResult> Execute(Func<Task<string>> readCode)
    {
        string code = await readCode();
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128 || code.Any(char.IsControl) || code != code.Trim())
            throw new ArgumentException("Missing or invalid watch code.");
        if (!queries.TryAdmit())
        {
            Response.Headers.RetryAfter = "1";
            return StatusCode(429, new { error = "rate_limited" });
        }
        try { return new JsonResult(await queries.QueryAsync(code, HttpContext.RequestAborted)); }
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
        if (props.Length != 1 || props[0].Name != "watchCode" || props[0].Value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Invalid request");
        return props[0].Value.GetString() ?? "";
    }
}
