using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using StandaloneSpectator.Services;

await TicketLifecycle();
await TicketCapacity();
SecurityRules();
SecurityCapacity();
Console.WriteLine("Security unit smoke passed: ticket lifecycle/capacity, UA spoofing, normalized IP rules, concurrent bounded tracking.");

static AuthenticationTicket Ticket(DateTimeOffset expires, string user = "administrator") => new(
    new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user) }, AdminAuthentication.Scheme)),
    new AuthenticationProperties { ExpiresUtc = expires }, AdminAuthentication.Scheme);

static async Task TicketLifecycle()
{
    var clock = new TestClock();
    var store = new AdminTicketStore(clock);
    var original = Ticket(clock.GetUtcNow().AddHours(1));
    var first = await store.StoreAsync(original);
    var second = await store.StoreAsync(Ticket(clock.GetUtcNow().AddHours(2), "second"));
    Check(first != second, "separate logins have separate session identifiers");
    original.Properties.ExpiresUtc = clock.GetUtcNow().AddDays(1);
    var retrieved = await store.RetrieveAsync(first);
    Check(retrieved?.Properties.ExpiresUtc == clock.GetUtcNow().AddHours(1), "caller mutation cannot change stored ticket");
    ((ClaimsIdentity)retrieved!.Principal.Identity!).RemoveClaim(retrieved.Principal.FindFirst(ClaimTypes.NameIdentifier));
    Check((await store.RetrieveAsync(first))!.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value == "administrator", "returned tickets cannot mutate stored principal");
    await store.RemoveAsync(first);
    Check(await store.RetrieveAsync(first) == null, "logout revokes copied session identifiers");
    Check((await store.RetrieveAsync(second))!.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value == "second", "logout leaves independent session valid");
    await store.RenewAsync(first, Ticket(clock.GetUtcNow().AddDays(1)));
    Check(await store.RetrieveAsync(first) == null, "late renewal cannot resurrect revoked ticket");

    var absolute = await store.StoreAsync(Ticket(clock.GetUtcNow().AddHours(1)));
    clock.Advance(TimeSpan.FromMinutes(30));
    await store.RenewAsync(absolute, Ticket(clock.GetUtcNow().AddHours(12)));
    clock.Advance(TimeSpan.FromMinutes(30));
    Check(await store.RetrieveAsync(absolute) == null, "renewal cannot extend absolute expiry, including exact boundary");
    Check(await store.RetrieveAsync(second) != null, "longer independent session remains valid");
    var expired = Ticket(clock.GetUtcNow());
    Expect<InvalidOperationException>(() => store.StoreAsync(expired).GetAwaiter().GetResult(), "expired ticket cannot be admitted");
    var clamped = await store.StoreAsync(Ticket(clock.GetUtcNow().AddDays(30)));
    clock.Advance(AdminAuthentication.SessionLifetime);
    Check(await store.RetrieveAsync(clamped) == null, "requested lifetime cannot exceed 12-hour maximum");
    Check(await store.RetrieveAsync("unknown") == null, "unknown sessions rejected");
    Console.WriteLine("PASS ticket revocation, independent sessions, expiry boundaries, defensive copies, non-extending renewal.");
}

static async Task TicketCapacity()
{
    var clock = new TestClock();
    var store = new AdminTicketStore(clock);
    var admitted = new ConcurrentBag<string>();
    int rejected = 0;
    Parallel.For(0, AdminTicketStore.Capacity * 2, _ =>
    {
        try { admitted.Add(store.StoreAsync(Ticket(clock.GetUtcNow().AddHours(1))).GetAwaiter().GetResult()); }
        catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
    });
    Check(admitted.Count == AdminTicketStore.Capacity && rejected == AdminTicketStore.Capacity, "concurrent admission cannot exceed session capacity");
    Check(admitted.Distinct().Count() == admitted.Count, "concurrent sessions have distinct identifiers");
    foreach (var key in admitted) Check(await store.RetrieveAsync(key) != null, "capacity pressure does not evict valid sessions");
    var removed = admitted.First();
    await store.RemoveAsync(removed);
    var replacement = await store.StoreAsync(Ticket(clock.GetUtcNow().AddHours(1)));
    Check(await store.RetrieveAsync(replacement) != null, "revocation frees admission capacity");
    clock.Advance(TimeSpan.FromHours(1));
    var afterExpiry = await store.StoreAsync(Ticket(clock.GetUtcNow().AddHours(1)));
    Check(await store.RetrieveAsync(afterExpiry) != null, "expired sessions are pruned on admission");
    foreach (var key in admitted) Check(await store.RetrieveAsync(key) == null, "expired or removed tickets remain invalid after capacity recovery");
    Console.WriteLine("PASS concurrent ticket capacity, refusal without eviction, revocation/expiry capacity recovery.");
}

static void SecurityRules()
{
    const string mod = "AstralParty.Toys Mod/1.0 (HandViewerMod)";
    var security = new SecurityManager(18743, 18744, true, 2) { AutoJailEnabled = false };
    Check(security.TryAdmitRateLimit("192.0.2.1", mod, out _, out _, out _), "Mod first request admitted");
    Check(security.TryAdmitRateLimit("192.0.2.1", mod, out _, out _, out _), "Mod second request admitted");
    Check(!security.TryAdmitRateLimit("192.0.2.1", mod, out var remaining, out var limit, out var retry) && remaining == 0 && limit == 2 && retry > 0,
        "forged Mod UA receives same rate limit");
    Check(security.CheckMaliciousUa(mod + " sqlmap", out _), "Mod text cannot hide scanner UA");
    security.AddCustomBlockedUa("HandViewerMod");
    Check(security.CheckMaliciousUa(mod, out _), "Mod text cannot bypass explicit UA rule");
    using (var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(security.GetStatusSnapshot())))
        Check(snapshot.RootElement.GetProperty("trustedClients").GetArrayLength() == 0, "dashboard advertises no UA trust exemptions");

    security.AddWhitelist(" ::ffff:192.0.2.5 ", "mapped");
    Check(security.IsWhitelisted("192.0.2.5") && security.IsWhitelisted("::ffff:192.0.2.5"), "mapped whitelist normalized");
    for (var i = 0; i < 4; i++) Check(security.TryAdmitRateLimit("192.0.2.5", "browser", out _, out _, out _), "explicit administrator whitelist preserved");
    security.RemoveWhitelist("::ffff:192.0.2.5");
    Check(!security.IsWhitelisted("192.0.2.5"), "mapped whitelist removal normalized");
    security.AddBlacklist("::ffff:192.0.2.6", "test");
    Check(!security.CheckIpAccess("192.0.2.6", out _, out _), "mapped blacklist matches IPv4");
    security.RemoveBlacklist("192.0.2.6");
    Check(security.CheckIpAccess("::ffff:192.0.2.6", out _, out _), "normalized blacklist removal");
    security.AddBlacklist("2001:0db8:0:0:0:0:0:1", "v6");
    Check(!security.CheckIpAccess("2001:db8::1", out _, out _), "equivalent IPv6 spellings match");
    foreach (var invalid in new[] { "", "not-an-ip", "192.0.2.1,192.0.2.2", "192.0.2.1/24" })
    {
        Expect<ArgumentException>(() => security.AddWhitelist(invalid, "bad"), "invalid whitelist input rejected");
        Expect<ArgumentException>(() => security.AddBlacklist(invalid, "bad"), "invalid blacklist input rejected");
    }
    Expect<ArgumentException>(() => security.AddBlacklist("192.0.2.8", "bad duration", int.MaxValue), "ban date overflow rejected");
    security.RateLimitPerMinute = int.MaxValue;
    security.AutoJailMinutes = int.MaxValue;
    security.AutoJailThreshold = int.MaxValue;
    Check(security.RateLimitPerMinute == 600 && security.AutoJailMinutes == 1440 && security.AutoJailThreshold == 100, "numeric policy limits bounded");
    Console.WriteLine("PASS spoofed UA has no exemption; IP rules normalize mapped IPv4/IPv6 and reject invalid values.");
}

static void SecurityCapacity()
{
    var security = new SecurityManager(18743, 18744, true, 1) { AutoJailThreshold = 1 };
    var admitted = new ConcurrentBag<string>();
    int rejected = 0;
    Parallel.For(0, SecurityManager.MaxTrackedIps * 2, i =>
    {
        var ip = Ip(i);
        if (security.TryAdmitRateLimit(ip, "browser", out _, out _, out _)) admitted.Add(ip);
        else Interlocked.Increment(ref rejected);
    });
    Check(admitted.Count == SecurityManager.MaxTrackedIps && rejected == SecurityManager.MaxTrackedIps,
        "concurrent new IPs cannot exceed rate counter capacity");
    foreach (var ip in admitted) Check(!security.TryAdmitRateLimit(ip, "browser", out _, out _, out _), "saturation preserves admitted IP counters");
    using (var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(security.GetStatusSnapshot())))
    {
        Check(snapshot.RootElement.GetProperty("activeRateLimitedIps").GetInt32() == SecurityManager.MaxTrackedIps, "rate counter map capped");
        Check(snapshot.RootElement.GetProperty("activeJailedCount").GetInt32() == SecurityManager.MaxTrackedIps, "automatic jail tracking bounded and functional");
    }
    Check(!security.TryAdmitRateLimit("198.51.100.1", "browser", out _, out _, out _), "unseen IP fails closed at capacity");

    var logins = new SecurityManager(18743, 18744);
    Parallel.For(0, SecurityManager.MaxTrackedIps * 2, i =>
    {
        for (var failure = 0; failure < 5; failure++) logins.RecordLoginFailure(Ip(i));
    });
    using (var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(logins.GetStatusSnapshot())))
        Check(snapshot.RootElement.GetProperty("activeLoginBlockedCount").GetInt32() == SecurityManager.MaxTrackedIps, "concurrent failed logins cannot exceed tracking capacity");
    Check(logins.IsLoginBlocked("198.51.100.2"), "untracked login denied when failure tracking saturated");
    using var bans = JsonDocument.Parse(JsonSerializer.Serialize(logins.GetActiveBans()));
    var trackedIp = bans.RootElement.GetProperty("loginLocked")[0].GetProperty("ip").GetString()!;
    logins.ResetLoginFailures(trackedIp);
    Check(!logins.IsLoginBlocked("198.51.100.2"), "explicit reset frees login tracking capacity");
    Console.WriteLine("PASS concurrent rate/login cardinality bounds, no active-counter eviction, bounded automatic bans.");
}

static string Ip(int i) => $"10.{(i >> 16) & 255}.{(i >> 8) & 255}.{i & 255}";
static void Check(bool condition, string label)
{
    if (!condition) throw new Exception("Security unit smoke failed: " + label);
}
static void Expect<T>(Action action, string label) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception("Security unit smoke failed: " + label);
}
sealed class TestClock : TimeProvider
{
    DateTimeOffset utc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => utc;
    public void Advance(TimeSpan duration) => utc += duration;
}
