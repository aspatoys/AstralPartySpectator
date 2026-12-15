using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spectator.Api.Engine;
using Spectator.Api.Services;
using Spectator.Shared.Analytics;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;
using Xunit;

namespace Spectator.Tests;

public sealed class FrameAndProtocolTests
{
    [Fact]
    public async Task Frame_RoundTripsBigEndianWireFormat()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        var frame = new Frame(987654321L, 5191, 101L, 0L, 0, payload, 2, 1, 0);
        var encoded = frame.Encode();
        Assert.Equal(Frame.HeaderLength + payload.Length, encoded.Length);

        await using var ms = new MemoryStream(encoded);
        var decoded = await Frame.ReadAsync(ms);

        Assert.Equal(frame.SessionId, decoded.SessionId);
        Assert.Equal(frame.Command, decoded.Command);
        Assert.Equal(frame.Upsn, decoded.Upsn);
        Assert.Equal(frame.Version1, decoded.Version1);
        Assert.Equal(frame.Version2, decoded.Version2);
        Assert.Equal(frame.Payload.ToArray(), decoded.Payload.ToArray());
    }

    [Fact]
    public void ModClientIdentity_ParsesHandViewerModAndBrowsers()
    {
        var mod = ModClientIdentity.Parse("AstralParty.Toys Mod/1.0.7 (HandViewerMod)");
        Assert.Equal("AstralParty.Toys", mod.Client);
        Assert.Equal("1.0.7", mod.Version);

        var standalone = ModClientIdentity.Parse("HandViewerMod/2.3.1");
        Assert.Equal("HandViewerMod", standalone.Client);
        Assert.Equal("2.3.1", standalone.Version);

        var browser = ModClientIdentity.Parse("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36");
        Assert.Equal("Browser", browser.Client);
    }

    [Fact]
    public void QueryService_ClassifiesRoomVsAccountErrorsAccurately()
    {
        Assert.True(QueryService.IsClientOrRoomRejection(new UnsupportedSpectatorModeException()));
        Assert.True(QueryService.IsClientOrRoomRejection(new OfficialRpcException(11081, 5192)));
        Assert.False(QueryService.IsClientOrRoomRejection(new OfficialRpcException(10000, 5002)));
        Assert.False(QueryService.IsClientOrRoomRejection(new OfficialRpcException(12014, 5192)));
        Assert.False(QueryService.IsClientOrRoomRejection(new SessionKickedException()));
    }

    [Fact]
    public void SpectatorRegion_NormalizesAliasesAndRejectsInvalidValues()
    {
        Assert.True(SpectatorRegion.TryNormalizeQuery(null, out var r1) && r1 == SpectatorRegion.China);
        Assert.True(SpectatorRegion.TryNormalizeQuery("", out var r2) && r2 == SpectatorRegion.China);
        Assert.True(SpectatorRegion.TryNormalizeQuery("CN", out var r3) && r3 == SpectatorRegion.China);
        Assert.True(SpectatorRegion.TryNormalizeQuery("china", out var r4) && r4 == SpectatorRegion.China);
        Assert.True(SpectatorRegion.TryNormalizeQuery("int", out var r5) && r5 == SpectatorRegion.Abroad);
        Assert.True(SpectatorRegion.TryNormalizeQuery("INTL", out var r6) && r6 == SpectatorRegion.Abroad);
        Assert.True(SpectatorRegion.TryNormalizeQuery("abroad", out var r7) && r7 == SpectatorRegion.Abroad);
        Assert.True(SpectatorRegion.TryNormalizeQuery("global", out var r8) && r8 == SpectatorRegion.Abroad);
        Assert.False(SpectatorRegion.TryNormalizeQuery("mars", out _));
        Assert.Equal(SpectatorRegion.Abroad, SpectatorRegion.InferFromHostOrField("", "game-int-01.star-engine.com"));
        Assert.Equal(SpectatorRegion.China, SpectatorRegion.InferFromHostOrField("", "se-jump-cn-01.feimogames.com"));
    }

    [Fact]
    public void SpectatorSession_TryParseJwtExpiry_ReadsExpAndIgnoresOpaqueTokens()
    {
        var exp = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var jwt = BuildJwt(exp.ToUnixTimeSeconds());
        Assert.Equal(exp.UtcDateTime, SpectatorSession.TryParseJwtExpiry(jwt));
        Assert.Null(SpectatorSession.TryParseJwtExpiry("opaque-cn-session-token"));
        Assert.Null(SpectatorSession.TryParseJwtExpiry(""));
    }

    [Fact]
    public async Task SpectatorSession_InspectsChinaAndAbroadCredentialsAndRejectsExpiredJwt()
    {
        var protocolDir = LocateProtocolDirectory();
        using var protocol = new ProtocolMessages(protocolDir);

        var cnBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "China",
            ["China"] = new Dictionary<string, object?> { ["Sid"] = "cn-opaque-sid" },
        }));
        var cnHandoff = new AuthHandoff("", DateTime.UtcNow, "se-jump-cn-01.feimogames.com", 8800, "3.3.0",
            Convert.ToBase64String(cnBytes), 2, 0, 0, "china");
        var (cnRegion, cnExp) = SpectatorSession.InspectCredential(protocol, cnHandoff);
        Assert.Equal(SpectatorRegion.China, cnRegion);
        Assert.Null(cnExp);

        var futureExp = DateTimeOffset.UtcNow.AddMinutes(45).ToUnixTimeSeconds();
        var intBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "Abroad",
            ["Abroad"] = new Dictionary<string, object?> { ["Source"] = 2, ["Sid"] = BuildJwt(futureExp) },
        }));
        var intHandoff = new AuthHandoff("", DateTime.UtcNow, "game-int-01.star-engine.com", 8800, "3.3.0",
            Convert.ToBase64String(intBytes), 2, 0, 0, "abroad");
        var (intRegion, intExp) = SpectatorSession.InspectCredential(protocol, intHandoff);
        Assert.Equal(SpectatorRegion.Abroad, intRegion);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(futureExp).UtcDateTime, intExp);

        // Region mismatch must be rejected
        var mismatch = intHandoff with { Region = "china" };
        Assert.Throws<InvalidDataException>(() => SpectatorSession.InspectCredential(protocol, mismatch));

        // Expired international JWT fails before dialing TCP
        var expiredExp = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
        var expiredBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "Abroad",
            ["Abroad"] = new Dictionary<string, object?> { ["Source"] = 2, ["Sid"] = BuildJwt(expiredExp) },
        }));
        var expiredHandoff = new AuthHandoff("", DateTime.UtcNow, "127.0.0.1", 1, "3.3.0",
            Convert.ToBase64String(expiredBytes), 2, 0, 0, "abroad");
        await using var session = new SpectatorSession(protocol, expiredHandoff);
        await Assert.ThrowsAsync<CredentialExpiredException>(() => session.LoginAsync(CancellationToken.None));
    }

    internal static string BuildJwt(long expUnixSeconds)
    {
        static string Base64Url(string text) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Base64Url("{\"alg\":\"HS256\",\"typ\":\"JWT\"}")}.{Base64Url($"{{\"exp\":{expUnixSeconds}}}")}.sig";
    }

    internal static string LocateProtocolDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "protocol");
            if (File.Exists(Path.Combine(candidate, "AstralParty.Runtime.dll")))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate data/protocol directory for tests.");
    }
}

public sealed class StorageAndAnalyticsTests : IDisposable
{
    private readonly string tempDir;

    public StorageAndAnalyticsTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "spectator-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
    }

    [Fact]
    public void CredentialStore_SavesLoadsAndReadsLegacyAesGcm()
    {
        var store = new CredentialStore(Path.Combine(tempDir, "creds"));
        var handoff = new AuthHandoff("", DateTime.UtcNow, "se-jump-cn-01.feimogames.com", 8800, "3.3.0",
            Convert.ToBase64String([1, 2, 3, 4]), 2, 0, 0);

        store.Save("default", handoff);
        Assert.True(store.HasCredentials("default"));
        var loaded = store.TryLoad("default");
        Assert.NotNull(loaded);
        Assert.Equal(handoff.Host, loaded!.Host);
        Assert.Equal(2, loaded.ProtocolVersion1);

        // Legacy APSC1 compatibility
        var key = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var magic = "APSC1"u8.ToArray();
        var plain = JsonSerializer.SerializeToUtf8Bytes(handoff, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plain, cipher, tag, magic);

        var envelope = magic.Concat(nonce).Concat(tag).Concat(cipher).ToArray();
        var legacyParsed = CredentialStore.ParseLegacy(envelope, key);
        Assert.Equal(handoff.Host, legacyParsed.Host);
    }

    [Fact]
    public void SpectatorStore_ManagesAccountsSwitchesPoliciesAndKeepAliveOverride()
    {
        var opts = new SpectatorOptions { DataDirectory = tempDir, KeepAliveEnabled = false, KeepAliveIdleSeconds = 45 };
        var store = new SpectatorStore(opts.SpectatorDbPath, opts);

        var initial = store.ListAccounts();
        Assert.Single(initial);
        Assert.Equal("default", initial[0].Id);

        store.CreateAccount("acc2", "备用号");
        Assert.Equal(2, store.ListAccounts().Count);

        store.UpdateAccount("acc2", "备用号2", false);
        Assert.False(store.GetAccount("acc2")!.Enabled);

        var sw = store.UpsertEndpointSwitch("page:/", false, 503, "维护中");
        Assert.False(sw.Enabled);

        var cp = store.UpsertClientPolicy("HandViewerMod", "1.0.5", false, 30, "建议升级", "1.1.0", "https://example.com/mod");
        Assert.Equal("1.0.5", cp.Version);

        var sec = store.UpdateSecurityConfig(true, 90, true, true, true, 60);
        Assert.True(sec.EffectiveKeepAliveEnabled);
        Assert.Equal(60, sec.EffectiveKeepAliveIdleSeconds);

        var rule = store.UpsertIpRule("192.0.2.10", "ban", "spam", 24);
        Assert.Equal("ban", rule.Kind);
        Assert.True(store.RemoveIpRule("192.0.2.10"));
    }

    [Fact]
    public void AnalyticsStore_RecordsQueriesComputesOverviewAndExportsCsv()
    {
        var dbPath = Path.Combine(tempDir, "analytics.db");
        var store = new AnalyticsStore(dbPath, new AnalyticsOptions { RetentionDays = 30 }, collectRequests: false);
        var now = DateTime.UtcNow;

        store.FlushBatch(
        [
            new AnalyticsEntry(now.AddMinutes(-5), "203.0.113.1", "203.0.113.1", "GET", "/query", 200, 420, "query", "ok", "ABC123", "AstralParty.Toys", "1.0.7", "AstralParty.Toys Mod/1.0.7", null),
            new AnalyticsEntry(now.AddMinutes(-4), "203.0.113.2", "203.0.113.2", "GET", "/query", 200, 8, "query", "cache_hit", "ABC123", "AstralParty.Toys", "1.0.7", "AstralParty.Toys Mod/1.0.7", null),
            new AnalyticsEntry(now.AddMinutes(-3), "203.0.113.3", "203.0.113.3", "GET", "/query", 409, 310, "query", "room_invalid", "DEAD99", "Browser", "web", "Mozilla/5.0 Chrome/130", 11081),
            new AnalyticsEntry(now.AddMinutes(-2), "203.0.113.9", "203.0.113.9", "GET", "/wp-login.php", 404, 2, "unknown", "not_found", null, "unknown", "unknown", "curl/8.0", null),
        ]);

        var overview = store.GetOverview("24h");
        Assert.Equal(4, overview.Kpi.TotalRequests);
        Assert.Equal(3, overview.Kpi.TotalQueries);
        Assert.Equal(2, overview.Kpi.SuccessQueries);
        Assert.Equal(1, overview.Kpi.CacheHits);
        Assert.Equal(2, overview.Kpi.ErrorRequests);
        Assert.Equal(2, overview.Kpi.UniqueWatchCodes);
        Assert.NotEmpty(overview.Series);
        Assert.NotEmpty(overview.ProbePaths);

        var page = store.QueryRequests(new AnalyticsFilter(WatchCode: "ABC123"), 1, 10);
        Assert.Equal(2, page.Total);

        var csv = store.ExportCsv(new AnalyticsFilter());
        Assert.Contains("ABC123", csv);
        Assert.Contains("/wp-login.php", csv);
    }

    [Fact]
    public async Task AccountPoolService_IsolatesRegionsAndVersionBlocksAndExpiredJwt()
    {
        var opts = new SpectatorOptions
        {
            DataDirectory = tempDir,
            ProtocolDirectory = FrameAndProtocolTests.LocateProtocolDirectory(),
            KeepAliveEnabled = false,
            KeepAliveIdleSeconds = 45,
        };
        var store = new SpectatorStore(opts.SpectatorDbPath, opts);
        var creds = new CredentialStore(opts.CredentialsDirectory);
        using var protocol = new ProtocolMessages(opts.ProtocolDirectory);
        var policies = new PolicyCacheService(store);

        store.CreateAccount("int-live", "国际服主号");
        store.CreateAccount("int-expired", "国际服过期号");

        var cnBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "China",
            ["China"] = new Dictionary<string, object?> { ["Sid"] = "cn-sid" },
        }));
        var intLiveBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "Abroad",
            ["Abroad"] = new Dictionary<string, object?> { ["Source"] = 2, ["Sid"] = FrameAndProtocolTests.BuildJwt(DateTimeOffset.UtcNow.AddMinutes(40).ToUnixTimeSeconds()) },
        }));
        var intExpiredBytes = protocol.MessageBytes(protocol.Create("party.protocol.ConnectC2S", new Dictionary<string, object?>
        {
            ["Auth"] = "Abroad",
            ["Abroad"] = new Dictionary<string, object?> { ["Source"] = 2, ["Sid"] = FrameAndProtocolTests.BuildJwt(DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds()) },
        }));

        creds.Save("default", new AuthHandoff("", DateTime.UtcNow, "se-jump-cn-01.feimogames.com", 8800, "3.3.0", Convert.ToBase64String(cnBytes), 2, 0, 0, "china"));
        creds.Save("int-live", new AuthHandoff("", DateTime.UtcNow, "game-int-01.star-engine.com", 8800, "3.3.0", Convert.ToBase64String(intLiveBytes), 2, 0, 0, "abroad"));
        creds.Save("int-expired", new AuthHandoff("", DateTime.UtcNow, "game-int-01.star-engine.com", 8800, "3.3.0", Convert.ToBase64String(intExpiredBytes), 2, 0, 0, "abroad"));

        await using var pool = new AccountPoolService(store, creds, protocol, policies, NullLogger<AccountPoolService>.Instance);

        var cnPicks = pool.PickOrderedAvailable(SpectatorRegion.China);
        var intPicks = pool.PickOrderedAvailable(SpectatorRegion.Abroad);
        Assert.Single(cnPicks);
        Assert.Equal("default", cnPicks[0].Id);
        Assert.Single(intPicks);
        Assert.Equal("int-live", intPicks[0].Id);

        // Blocking China version does not affect Abroad
        pool.RecordResourceVersionFailure(cnPicks[0], new UnsupportedResourceVersionException(3, 0, 2, 0));
        Assert.NotNull(pool.GetResourceVersionBlock(SpectatorRegion.China));
        Assert.Null(pool.GetResourceVersionBlock(SpectatorRegion.Abroad));

        var regions = pool.GetRegionStatuses();
        Assert.False(regions[SpectatorRegion.China].Ready);
        Assert.True(regions[SpectatorRegion.China].VersionBlocked);
        Assert.True(regions[SpectatorRegion.Abroad].Ready);
        Assert.Equal(1, regions[SpectatorRegion.Abroad].AvailableAccounts);
        Assert.Equal(2, regions[SpectatorRegion.Abroad].TotalAccounts);
    }

    public void Dispose()
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
    }
}
