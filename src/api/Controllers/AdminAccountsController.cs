using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
[Route("api/admin/accounts")]
public sealed class AdminAccountsController : ControllerBase
{
    readonly AccountPool pool;
    readonly ProtocolSchema schema;
    readonly Action<string> log;
    public AdminAccountsController(AccountPool pool, ProtocolSchema schema, Action<string> log) { this.pool = pool; this.schema = schema; this.log = log; }

    [HttpGet]
    public IActionResult List() => Ok(new { accounts = pool.List(), total = pool.Count, available = pool.AvailableCount });

    [HttpGet("{id}")]
    public IActionResult Get(string id)
    {
        try { var s = pool.Get(id); return s == null ? NotFound(new { error = "not_found" }) : Ok(s); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_id", message = e.Message }); }
    }

    public sealed record CreateRequest(string Id, string? Label);
    [HttpPost]
    public IActionResult Create([FromBody] CreateRequest req)
    {
        try { var s = pool.Create(req?.Id ?? "", req?.Label); return StatusCode(201, s); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_account", message = e.Message }); }
    }

    public sealed record UpdateRequest(string? Label, bool? Enabled);
    [HttpPut("{id}")]
    public IActionResult Update(string id, [FromBody] UpdateRequest req)
    {
        try { var s = pool.Update(id, req?.Label, req?.Enabled); return Ok(s); }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_account", message = e.Message }); }
    }

    [HttpDelete("{id}")]
    public IActionResult Delete(string id)
    {
        try { pool.Delete(id); return Ok(new { status = "deleted", id }); }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return BadRequest(new { error = "invalid_account", message = e.Message }); }
    }

    [HttpPost("{id}/credentials/files")]
    [RequestSizeLimit(262144)]
    public async Task<IActionResult> UploadFiles(string id, [FromForm] IFormFile? auth, [FromForm] IFormFile? key, [FromForm] IFormFile? authFile = null, [FromForm] IFormFile? credential = null)
    {
        if (credential != null)
        {
            if (auth != null || authFile != null || key != null) return BadRequest(new { error = "ambiguous_credential_files" });
            if (credential.Length is <= 0 or > 131072) return BadRequest(new { error = "invalid_size" });
            byte[] bytes;
            using (var ms = new MemoryStream()) { await credential.CopyToAsync(ms, HttpContext.RequestAborted); bytes = ms.ToArray(); }
            try { return Ok(pool.UploadHandoff(id, CredentialStore.ReadJson(bytes))); }
            catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
            catch (Exception e) when (e is ArgumentException or InvalidDataException) { return BadRequest(new { error = "invalid_credential", message = e.Message }); }
            finally { Array.Clear(bytes); }
        }
        // Tolerate common field names: auth/key or authFile/keyFile
        var authF = auth ?? authFile;
        if (authF == null) return BadRequest(new { error = "missing_auth_file" });
        if (key == null) return BadRequest(new { error = "missing_key_file" });
        if (authF.Length > 131072 || key.Length != 32) return BadRequest(new { error = "invalid_size", message = "account.auth <=128KB, account.key == 32 bytes" });
        byte[] authBytes, keyBytes;
        using (var ms = new MemoryStream()) { await authF.CopyToAsync(ms, HttpContext.RequestAborted); authBytes = ms.ToArray(); }
        using (var ms = new MemoryStream()) { await key.CopyToAsync(ms, HttpContext.RequestAborted); keyBytes = ms.ToArray(); }
        try
        {
            var s = pool.UploadFiles(id, authBytes, keyBytes);
            log($"admin upload credential files account={id} size={authBytes.Length}");
            return Ok(s);
        }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (Exception e) when (e is ArgumentException or InvalidDataException) { return BadRequest(new { error = "invalid_credential", message = e.Message }); }
        finally { Array.Clear(authBytes); Array.Clear(keyBytes); }
    }

    [HttpPost("{id}/credentials/handoff")]
    [RequestSizeLimit(131072)]
    public IActionResult UploadHandoff(string id, [FromBody] AuthHandoff handoff)
    {
        if (handoff == null) return BadRequest(new { error = "invalid_credential" });
        try { var s = pool.UploadHandoff(id, handoff); log($"admin upload handoff account={id} host={handoff.Host}"); return Ok(s); }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (Exception e) when (e is ArgumentException or InvalidDataException) { return BadRequest(new { error = "invalid_credential", message = e.Message }); }
    }

    [HttpPost("{id}/reload")]
    public IActionResult Reload(string id)
    {
        try { var s = pool.Reload(id); return Ok(s); }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (Exception e) when (e is ArgumentException or InvalidDataException) { return BadRequest(new { error = "invalid_credential", message = e.Message }); }
    }

    [HttpPost("{id}/test")]
    public async Task<IActionResult> Test(string id)
    {
        AccountSlot? slot;
        try { slot = pool.GetSlot(id); } catch (ArgumentException e) { return BadRequest(new { error = "invalid_id", message = e.Message }); }
        if (slot == null) return NotFound(new { error = "not_found" });
        var handoff = slot.Handoff;
        if (handoff == null) return BadRequest(new { error = "no_credentials", message = "no credential uploaded" });
        if (!await slot.Gate.WaitAsync(TimeSpan.FromSeconds(5), HttpContext.RequestAborted)) return StatusCode(503, new { error = "account_busy" });
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            await using var client = new SpectatorClient(schema.Get(), handoff, log);
            await client.Login(cts.Token);
            pool.RecordSuccess(slot);
            var st = pool.Get(id);
            return Ok(new { ok = true, account = st, message = "login ok" });
        }
        catch (Exception e)
        {
            pool.RecordFailure(slot, e is OfficialRpcException rpc ? rpc.Code.ToString() : e.GetType().Name, cooldown: TimeSpan.FromSeconds(30));
            return StatusCode(502, new { ok = false, error = e.GetType().Name, message = "login failed", account = pool.Get(id) });
        }
        finally { slot.Gate.Release(); }
    }

    public sealed record ResourceVersionRequest(int Version1, int Version2);

    /// <summary>Re-aligns the accepted resource version after a game update.</summary>
    [HttpPost("{id}/resource-version")]
    public IActionResult UpdateResourceVersion(string id, [FromBody] ResourceVersionRequest req)
    {
        try
        {
            var s = pool.UpdateAcceptedResourceVersion(id, req?.Version1 ?? -1, req?.Version2 ?? -1);
            log($"admin resource version updated account={id} version={req!.Version1}.{req.Version2}");
            return Ok(s);
        }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_account", message = e.Message }); }
        catch (KeyNotFoundException) { return NotFound(new { error = "not_found" }); }
        catch (InvalidDataException e) { return BadRequest(new { error = "invalid_credential", message = e.Message }); }
    }
}
