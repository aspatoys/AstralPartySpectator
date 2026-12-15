using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Spectator.Admin.Api.Services;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Admin.Api.Controllers;

[ApiController]
[Route("api/admin/accounts")]
[Tags("Admin Accounts")]
public sealed class AdminAccountsController(
    SpectatorStore store,
    CredentialStore credentials,
    PublicApiBridge bridge) : ControllerBase
{
    public sealed record CreateAccountRequest(string Id, string? Label);
    public sealed record UpdateAccountRequest(string? Label, bool? Enabled);
    public sealed record ResourceVersionRequest(int Version1, int Version2);

    [HttpGet]
    [ProducesResponseType<AccountPoolSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AccountPoolSummaryDto>> List()
    {
        var live = await bridge.TryGetAccountsAsync(HttpContext.RequestAborted);
        if (live is not null) return Ok(live);

        // Fallback to SQLite + disk when Public API is unreachable
        var sec = store.GetSecurityConfig();
        var records = store.ListAccounts();
        var list = records.Select(r =>
        {
            AuthHandoff? h = null;
            try { h = credentials.TryLoad(r.Id); } catch { /* ignore */ }
            var inferredRegion = h is null ? null : SpectatorRegion.InferFromHostOrField(h.Region, h.Host);
            bool avail = r.Enabled && h is not null && (r.CooldownUntilUtc is null || r.CooldownUntilUtc <= DateTime.UtcNow);
            return new AccountStatusDto(
                Id: r.Id, Label: r.Label, Enabled: r.Enabled, HasCredentials: h is not null,
                Host: h?.Host, Port: h?.Port, ClientVersion: h?.ClientVersion, CapturedUtc: h?.CapturedUtc,
                CreatedUtc: r.CreatedUtc, LastTestUtc: r.LastTestUtc, LastSuccessUtc: r.LastSuccessUtc,
                LastFailureUtc: r.LastFailureUtc, CooldownUntilUtc: r.CooldownUntilUtc, LastError: r.LastError,
                SuccessCount: r.SuccessCount, FailureCount: r.FailureCount, KickCount: r.KickCount,
                ConsecutiveFailures: r.ConsecutiveFailures, InFlight: 0, KeepAliveConnected: false,
                AcceptedVersion1: h?.ProtocolVersion1 ?? 0, AcceptedVersion2: h?.ProtocolVersion2 ?? 0,
                ServerVersion1: 0, ServerVersion2: 0, IsAvailable: avail, Region: inferredRegion);
        }).ToArray();

        return Ok(new AccountPoolSummaryDto(
            TotalAccounts: list.Length,
            AvailableAccounts: list.Count(a => a.IsAvailable),
            KeepAliveEnabled: sec.EffectiveKeepAliveEnabled,
            KeepAliveIdleSeconds: sec.EffectiveKeepAliveIdleSeconds,
            ObservedServerVersion1: 0,
            ObservedServerVersion2: 0,
            Accounts: list));
    }

    [HttpPost]
    [ProducesResponseType<AccountRecord>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CreateAccountRequest req)
    {
        try
        {
            var created = store.CreateAccount(req.Id, req.Label);
            await bridge.NotifyAccountsReloadAsync(HttpContext.RequestAborted);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid account", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPatch("{id}")]
    [ProducesResponseType<AccountRecord>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateAccountRequest req)
    {
        try
        {
            var updated = store.UpdateAccount(id, req.Label, req.Enabled);
            await bridge.NotifyAccountsReloadAsync(HttpContext.RequestAborted);
            return Ok(updated);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid account", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        try
        {
            store.DeleteAccount(id);
            credentials.DeleteAccountFiles(id);
            await bridge.NotifyAccountsReloadAsync(HttpContext.RequestAborted);
            return Ok(new { deleted = true, id });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Problem(title: "Cannot delete account", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Upload account.json exported by AccountCredentialMod (or legacy account.auth + account.key).</summary>
    [HttpPost("{id}/credentials")]
    [RequestSizeLimit(262144)]
    public async Task<IActionResult> UploadCredentials(
        string id,
        [FromForm] IFormFile? credential,
        [FromForm] IFormFile? auth = null,
        [FromForm] IFormFile? key = null)
    {
        try
        {
            if (store.GetAccount(id) is null) return NotFound();

            AuthHandoff handoff;
            if (credential is not null)
            {
                if (credential.Length is <= 0 or > 131072)
                    return Problem(title: "Invalid file", detail: "account.json 大小不能超过 128 KB。", statusCode: 400);
                var bytes = await ReadAllBytesAsync(credential, HttpContext.RequestAborted);
                try { handoff = CredentialStore.ParseJson(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            else if (auth is not null && key is not null)
            {
                if (auth.Length is <= 0 or > 131072 || key.Length != 32)
                    return Problem(title: "Invalid legacy files", detail: "account.auth 需 <= 128 KB 且 account.key 需为 32 字节。", statusCode: 400);
                var authBytes = await ReadAllBytesAsync(auth, HttpContext.RequestAborted);
                var keyBytes = await ReadAllBytesAsync(key, HttpContext.RequestAborted);
                try { handoff = CredentialStore.ParseLegacy(authBytes, keyBytes); }
                finally
                {
                    CryptographicOperations.ZeroMemory(authBytes);
                    CryptographicOperations.ZeroMemory(keyBytes);
                }
            }
            else
            {
                return Problem(title: "Missing file", detail: "请上传 account.json 文件。", statusCode: 400);
            }

            credentials.Save(id, handoff);
            store.RecordAccountTest(id);
            await bridge.NotifyAccountsReloadAsync(HttpContext.RequestAborted);
            var region = SpectatorRegion.InferFromHostOrField(handoff.Region, handoff.Host);
            return Ok(new { ok = true, id, region, host = handoff.Host, port = handoff.Port, clientVersion = handoff.ClientVersion });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return Problem(title: "Invalid credentials", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("{id}/resource-version")]
    public async Task<IActionResult> SyncResourceVersion(string id, [FromBody] ResourceVersionRequest req)
    {
        try
        {
            if (store.GetAccount(id) is null) return NotFound();
            if (req.Version1 is < 0 or > 255 || req.Version2 is < 0 or > 255)
                return Problem(title: "Invalid version", detail: "资源版本号必须在 0..255 之间。", statusCode: 400);

            var current = credentials.TryLoad(id);
            if (current is null)
                return Problem(title: "No credentials", detail: "该账号尚未上传凭据文件。", statusCode: 400);

            var updated = current with { ProtocolVersion1 = req.Version1, ProtocolVersion2 = req.Version2 };
            credentials.Save(id, updated);
            store.RecordAccountTest(id);
            await bridge.NotifyAccountsReloadAsync(HttpContext.RequestAborted);
            return Ok(new { ok = true, id, version1 = req.Version1, version2 = req.Version2 });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return Problem(title: "Sync failed", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("{id}/test")]
    [ProducesResponseType<AccountTestResultDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AccountTestResultDto>> Test(string id)
    {
        try
        {
            var result = await bridge.TestAccountAsync(id, HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway,
                new AccountTestResultDto(false, "公共端 API 当前不可达，无法执行实时登录测试。", "public_api_unreachable", 0, null));
        }
    }

    private static async Task<byte[]> ReadAllBytesAsync(IFormFile file, CancellationToken ct)
    {
        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);
        return ms.ToArray();
    }
}
