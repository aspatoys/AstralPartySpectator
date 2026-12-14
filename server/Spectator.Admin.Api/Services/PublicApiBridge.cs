using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Admin.Api.Services;

/// <summary>
/// Internal HTTP client from Admin API to Public API (/internal/*) for live diagnostics,
/// live account pool state, login testing, and instant policy/account hot-reload.
/// </summary>
public sealed class PublicApiBridge(
    HttpClient http,
    IOptions<SpectatorOptions> options,
    ILogger<PublicApiBridge> logger)
{
    private readonly SpectatorOptions opts = options.Value;

    public async Task<RuntimeDiagnosticsDto?> TryGetDiagnosticsAsync(CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/internal/diagnostics");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<RuntimeDiagnosticsDto>(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Public API diagnostics unreachable.");
            return null;
        }
    }

    public async Task<AccountPoolSummaryDto?> TryGetAccountsAsync(CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/internal/accounts");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<AccountPoolSummaryDto>(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Public API live accounts unreachable.");
            return null;
        }
    }

    public async Task NotifyAccountsReloadAsync(CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Post, "/internal/accounts/reload");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Public API account reload notify failed.");
        }
    }

    public async Task NotifyPoliciesReloadAsync(CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Post, "/internal/policies/reload");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Public API policy reload notify failed.");
        }
    }

    public async Task<AccountTestResultDto> TestAccountAsync(string id, CancellationToken ct)
    {
        using var req = CreateRequest(HttpMethod.Post, $"/internal/accounts/{Uri.EscapeDataString(id)}/test");
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new KeyNotFoundException($"Account '{id}' not found.");
        var result = await resp.Content.ReadFromJsonAsync<AccountTestResultDto>(ct).ConfigureAwait(false);
        return result ?? new AccountTestResultDto(false, "公共端返回了空测试结果。", "empty_response", 0, null);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var baseUrl = (opts.InternalApiUrl ?? "http://localhost:5163").TrimEnd('/');
        var req = new HttpRequestMessage(method, baseUrl + relativePath);
        if (!string.IsNullOrEmpty(opts.InternalApiSecret))
        {
            req.Headers.Add("X-Spectator-Internal", opts.InternalApiSecret);
        }
        return req;
    }
}
