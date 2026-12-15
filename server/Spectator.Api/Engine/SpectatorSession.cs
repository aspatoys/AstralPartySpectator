using System.Collections;
using System.Globalization;
using System.Text.Json;
using Spectator.Shared.Models;

namespace Spectator.Api.Engine;

/// <summary>
/// Streamlined official PVE spectator session.
/// Supports both:
/// - One-shot mode (default): no heartbeat thread, immediate linear Connect -> Login -> Watch -> Snapshot -> fast Exit.
/// - Keep-alive mode (configurable): reuses an authenticated TCP connection across queries with lightweight 5s heartbeat
///   until idle expiry or server disconnect.
/// Never guesses or infers hidden/masked cards.
/// </summary>
public sealed class SpectatorSession : IAsyncDisposable
{
    private sealed record RawCard(int CardUid, int CardId, int PurifyNum, bool IsTemp, int BattleCost);
    private sealed record RawHand(bool Known, int Count, RawCard[] Cards, string Reason);
    private sealed record RawPlayer(string PlayerId, int Slot, string? Nick, int? HeroId, int? Hp, int? MaxHp, int? Gold, int? Attack, int? Defense);

    private static readonly Dictionary<short, string> PushMessageTypes = new()
    {
        [1001] = "KickS2C",
        [1016] = "GameFinishS2C",
        [1040] = "UpdateHeroAttrS2C",
        [1109] = "RoomHeroCardChangeS2C",
        [5008] = "SyncRoomS2C",
        [5192] = "WatchJoinRoomS2C",
        [5194] = "WatchRefreshRoomStateS2C",
        [5196] = "WatchExitRoomS2C",
    };

    private readonly ProtocolMessages protocol;
    private readonly AuthHandoff auth;
    private readonly bool keepAlive;
    private readonly object stateGate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<long, RawHand> hands = new();
    private readonly Dictionary<long, RawPlayer> players = new();

    private NativeTcpClient? tcp;
    private Task heartbeatTask = Task.CompletedTask;
    private long ownAccountId;
    private long stagedRoomId;
    private long roomId;
    private long focusPlayerId;
    private bool hasAuthority;
    private bool authenticated;
    private bool kicked;
    private int disposed;

    public SpectatorSession(ProtocolMessages protocol, AuthHandoff auth, bool keepAlive = false)
    {
        this.protocol = protocol;
        this.auth = auth;
        this.keepAlive = keepAlive;
    }

    public bool IsHealthy
    {
        get
        {
            lock (stateGate)
            {
                return disposed == 0 && authenticated && !kicked && tcp is { IsAlive: true };
            }
        }
    }

    public DateTime LastUsedUtc { get; private set; } = DateTime.UtcNow;

    public async Task LoginAsync(CancellationToken ct)
    {
        if (tcp is not null) throw new InvalidOperationException("Session already connected.");

        var requestBytes = Convert.FromBase64String(auth.ConnectRequestBase64);
        var (_, tokenExpiresUtc) = InspectCredential(protocol, auth, requestBytes);
        if (tokenExpiresUtc is { } expiry && expiry <= DateTime.UtcNow)
            throw new CredentialExpiredException(expiry);

        var client = new NativeTcpClient(rpcTimeout: TimeSpan.FromSeconds(15));
        client.FrameReceived += OnFrameReceived;
        tcp = client;

        await client.ConnectAsync(auth.Host, auth.Port, ct).ConfigureAwait(false);
        var response = await client.CallAsync(ProtocolMessages.CmdLogin, requestBytes, ct).ConfigureAwait(false);
        CheckResponse(response, 5002);

        var data = protocol.Parse("party.protocol.ConnectS2C", response.Payload.ToArray());
        long session = ToLong(ProtocolMessages.Get(data, "SessionId"));
        var player = ProtocolMessages.Get(data, "Player");
        long account = ToLong(player is null ? null : ProtocolMessages.Get(player, "Id"));
        if (session == 0 || account == 0)
            throw new InvalidDataException("Login response lacks an authenticated session/player.");

        lock (stateGate)
        {
            client.SessionId = session;
            ownAccountId = account;
            authenticated = true;
            LastUsedUtc = DateTime.UtcNow;
        }

        if (keepAlive)
        {
            heartbeatTask = RunHeartbeatAsync();
        }
    }

    public async Task<SpectatorSnapshotDto> WatchOnceAsync(string watchCode, SpectatorCatalog? catalog, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(watchCode) || watchCode.Length > 128 || watchCode.Any(char.IsControl))
            throw new ArgumentException("Invalid watch code.");

        EnsureAuthenticated();
        lock (stateGate)
        {
            ResetRoomLocked();
            LastUsedUtc = DateTime.UtcNow;
        }

        try
        {
            var joinFrame = await CallRpcAsync(ProtocolMessages.CmdWatchJoin, "WatchJoinRoomC2S",
                new Dictionary<string, object?> { ["WatchCode"] = watchCode }, ct).ConfigureAwait(false);
            var joined = protocol.Parse("party.protocol.WatchJoinRoomS2C", joinFrame.Payload.ToArray());

            int mapType = Convert.ToInt32(ProtocolMessages.Get(joined, "MapType"), CultureInfo.InvariantCulture);
            if (mapType is not (4 or 12))
            {
                lock (stateGate) ResetRoomLocked();
                throw new UnsupportedSpectatorModeException();
            }

            await CallRpcAsync(ProtocolMessages.CmdWatchRefresh, "WatchRefreshRoomStateC2S",
                new Dictionary<string, object?>
                {
                    ["RoomId"] = ProtocolMessages.Get(joined, "RoomId")!,
                    ["RoomServerId"] = ProtocolMessages.Get(joined, "RoomServerId")!,
                }, ct).ConfigureAwait(false);

            SpectatorSnapshotDto snapshot;
            lock (stateGate)
            {
                if (kicked) throw new SessionKickedException();
                if (!hasAuthority || tcp is not { IsAlive: true })
                    throw new InvalidOperationException("Official spectator snapshot was unavailable.");
                snapshot = BuildSnapshotLocked(catalog);
                LastUsedUtc = DateTime.UtcNow;
            }
            return snapshot;
        }
        finally
        {
            await ExitRoomBestEffortAsync().ConfigureAwait(false);
        }
    }

    private async Task ExitRoomBestEffortAsync()
    {
        bool shouldExit;
        lock (stateGate) shouldExit = hasAuthority && !kicked && tcp is { IsAlive: true };
        if (!shouldExit)
        {
            lock (stateGate) ResetRoomLocked();
            return;
        }

        try
        {
            // Keep exit bounded so it never slows down the HTTP response.
            using var exitCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(keepAlive ? 1500 : 700));
            await CallRpcAsync(ProtocolMessages.CmdWatchExit, "WatchExitRoomC2S", new Dictionary<string, object?>(), exitCts.Token)
                .ConfigureAwait(false);
        }
        catch
        {
            // In keep-alive mode, if exit failed, mark session unhealthy so next query reconnects cleanly.
            if (keepAlive)
            {
                lock (stateGate) authenticated = false;
            }
        }
        finally
        {
            lock (stateGate) ResetRoomLocked();
        }
    }

    private async Task<Frame> CallRpcAsync(short command, string requestType, Dictionary<string, object?> fields, CancellationToken ct)
    {
        var msg = protocol.Create("party.protocol." + requestType, fields);
        var bytes = protocol.MessageBytes(msg);
        var response = await tcp!.CallAsync(command, bytes, ct).ConfigureAwait(false);
        CheckResponse(response, (short)(command + 1));
        return response;
    }

    private void CheckResponse(Frame frame, short expectedCommand)
    {
        if (frame.Command != expectedCommand)
            throw new InvalidDataException($"Unexpected response command {frame.Command}; expected {expectedCommand}.");
        if (frame.Error != 0)
            throw new OfficialRpcException(frame.Error, frame.Command);
        ValidateResourceVersion(frame);
    }

    private void ValidateResourceVersion(Frame frame)
    {
        if (frame.Version1 > auth.ProtocolVersion1 || frame.Version2 > auth.ProtocolVersion2)
        {
            throw new UnsupportedResourceVersionException(frame.Version1, frame.Version2, auth.ProtocolVersion1, auth.ProtocolVersion2);
        }
    }

    private void EnsureAuthenticated()
    {
        lock (stateGate)
        {
            if (kicked) throw new SessionKickedException();
            if (!authenticated || tcp is not { IsAlive: true })
                throw new InvalidOperationException("Session is not authenticated or transport closed.");
        }
    }

    private void OnFrameReceived(Frame frame)
    {
        ValidateResourceVersion(frame);
        if (frame.Command == 1001)
        {
            lock (stateGate)
            {
                authenticated = false;
                kicked = true;
                ResetRoomLocked();
            }
            return;
        }

        if (frame.Error != 0)
        {
            lock (stateGate) ResetRoomLocked();
            return;
        }

        if (!PushMessageTypes.TryGetValue(frame.Command, out var msgType)) return;
        var parsed = protocol.Parse("party.protocol." + msgType, frame.Payload.ToArray());
        lock (stateGate) ApplyProtocolMessageLocked(frame.Command, parsed);
    }

    private void ApplyProtocolMessageLocked(short cmd, object data)
    {
        switch (cmd)
        {
            case 1001:
            case 1016:
            case 5196:
                ResetRoomLocked();
                return;

            case 5192:
                ResetRoomLocked();
                var map = ToLong(ProtocolMessages.Get(data, "MapType"));
                if (map is 4 or 12) stagedRoomId = ToLong(ProtocolMessages.Get(data, "RoomId"));
                return;

            case 5194:
                var declared = ToLong(ProtocolMessages.Get(data, "RoomId"));
                var full = ProtocolMessages.Get(data, "Room");
                var innerRoom = full is null ? 0 : ToLong(ProtocolMessages.Get(full, "Id"));
                if (full is null || stagedRoomId == 0 || (declared != 0 && declared != stagedRoomId) || innerRoom != stagedRoomId)
                {
                    ResetRoomLocked();
                    return;
                }
                AcceptRoomLocked(full, initial: true);
                return;

            case 5008:
            case 1003:
                if (!hasAuthority) return;
                var sync = ProtocolMessages.Get(data, "Room");
                if (sync is null) { ResetRoomLocked(); return; }
                AcceptRoomLocked(sync, initial: false);
                return;

            case 1109:
                if (hasAuthority)
                    ReplaceHandLocked(ToLong(ProtocolMessages.Get(data, "PlayerId")), ReadList(data, "Cards"));
                return;

            case 1040:
                if (!hasAuthority) return;
                foreach (var effect in ReadList(data, "EffectDatas"))
                {
                    var id = ToLong(ProtocolMessages.Get(effect, "PlayerId"));
                    var kind = ProtocolMessages.Get(effect, "DataCase")?.ToString();
                    if (kind == "Card")
                    {
                        var change = ProtocolMessages.Get(effect, "Card");
                        if (change is null) InvalidateHandLocked(id, 0);
                        else ReplaceHandLocked(id, ReadList(change, "Cards"));
                    }
                    else if (kind == "ConvertCard")
                    {
                        var convert = ProtocolMessages.Get(effect, "ConvertCard");
                        if (convert is null) InvalidateHandLocked(id, 0);
                        else ConvertHandLocked(id, ReadList(convert, "ConvertCards"));
                    }
                    if (players.TryGetValue(id, out var player) && !string.IsNullOrEmpty(kind))
                    {
                        var update = ProtocolMessages.TryGet(effect, kind);
                        if (update is not null)
                        {
                            players[id] = kind switch
                            {
                                "Hp" => player with { Hp = ToOptionalInt(update, "CurrHp"), MaxHp = ToOptionalInt(update, "MaxHp") },
                                "Gold" => player with { Gold = ToOptionalInt(update, "CurrGold") },
                                "Atk" => player with { Attack = ToOptionalInt(update, "CurrAtk") },
                                "Def" => player with { Defense = ToOptionalInt(update, "CurrDef") },
                                _ => player,
                            };
                        }
                    }
                }
                return;
        }
    }

    private void AcceptRoomLocked(object full, bool initial)
    {
        long id = ToLong(ProtocolMessages.Get(full, "Id"));
        long map = ToLong(ProtocolMessages.Get(full, "MapType"));
        long roomState = ToLong(ProtocolMessages.Get(full, "State"));
        var roster = ReadList(full, "Players");
        var viewers = ReadList(full, "WatchPlayers");

        if (id == 0 || id != (initial ? stagedRoomId : roomId) || roomState != 25 || map is not (4 or 12) ||
            !viewers.Any(p => ToLong(ProtocolMessages.Get(p, "Id")) == ownAccountId) ||
            roster.Any(p => ToLong(ProtocolMessages.Get(p, "Id")) == ownAccountId))
        {
            ResetRoomLocked();
            return;
        }

        hasAuthority = true;
        roomId = id;
        stagedRoomId = 0;
        hands.Clear();
        players.Clear();

        foreach (var player in roster)
        {
            long pid = ToLong(ProtocolMessages.Get(player, "Id"));
            if (pid <= 0 || players.ContainsKey(pid))
            {
                ResetRoomLocked();
                return;
            }
            var hero = ProtocolMessages.Get(player, "Hero");
            players[pid] = new RawPlayer(
                PlayerId: pid.ToString(CultureInfo.InvariantCulture),
                Slot: (int)ToLong(ProtocolMessages.Get(player, "Slot")),
                Nick: ProtocolMessages.Get(player, "Nick") as string,
                HeroId: hero is null ? null : ToOptionalInt(hero, "HeroId"),
                Hp: hero is null ? null : ToOptionalInt(hero, "Hp"),
                MaxHp: hero is null ? null : ToOptionalInt(hero, "MaxHp"),
                Gold: hero is null ? null : ToOptionalInt(hero, "Gold"),
                Attack: hero is null ? null : ToOptionalInt(hero, "Attack"),
                Defense: hero is null ? null : ToOptionalInt(hero, "Defense"));

            if (hero is null) InvalidateHandLocked(pid, 0);
            else ReplaceHandLocked(pid, ReadList(hero, "Cards"));
        }

        if (players.Count == 0)
        {
            ResetRoomLocked();
            return;
        }

        if (!players.ContainsKey(focusPlayerId))
        {
            focusPlayerId = players.Values
                .OrderBy(p => p.Slot)
                .Select(p => long.Parse(p.PlayerId, CultureInfo.InvariantCulture))
                .First();
        }
    }

    private void ReplaceHandLocked(long playerId, object[] values)
    {
        if (!players.ContainsKey(playerId)) return;
        var parsed = ParseCards(values);
        if (parsed is null)
        {
            InvalidateHandLocked(playerId, values.Length);
            return;
        }
        hands[playerId] = new RawHand(true, values.Length, parsed, "authoritative");
    }

    private void ConvertHandLocked(long playerId, object[] patches)
    {
        if (!players.ContainsKey(playerId)) return;
        if (!hands.TryGetValue(playerId, out var hand) || !hand.Known)
        {
            InvalidateHandLocked(playerId, hand?.Count ?? 0);
            return;
        }
        var updates = ParseCards(patches);
        if (updates is null || updates.Any(c => !hand.Cards.Any(old => old.CardUid == c.CardUid)))
        {
            InvalidateHandLocked(playerId, hand.Count);
            return;
        }
        var byUid = updates.ToDictionary(c => c.CardUid);
        hands[playerId] = new RawHand(true, hand.Count, hand.Cards.Select(c => byUid.GetValueOrDefault(c.CardUid, c)).ToArray(), "authoritative");
    }

    private void InvalidateHandLocked(long playerId, int count)
    {
        if (players.ContainsKey(playerId))
            hands[playerId] = new RawHand(false, count, [], "server_masked_or_incomplete");
    }

    private void ResetRoomLocked()
    {
        stagedRoomId = 0;
        roomId = 0;
        focusPlayerId = 0;
        hasAuthority = false;
        hands.Clear();
        players.Clear();
    }

    private SpectatorSnapshotDto BuildSnapshotLocked(SpectatorCatalog? catalog)
    {
        hands.TryGetValue(focusPlayerId, out var focusHand);
        bool focusKnown = hasAuthority && focusHand?.Known == true;

        var playerDtos = players.Values
            .OrderBy(p => p.Slot)
            .Select(p =>
            {
                long pid = long.Parse(p.PlayerId, CultureInfo.InvariantCulture);
                hands.TryGetValue(pid, out var h);
                bool known = hasAuthority && h?.Known == true;
                return new PlayerHandDto(
                    PlayerId: p.PlayerId,
                    Slot: p.Slot,
                    Nick: p.Nick,
                    HeroId: p.HeroId,
                    HeroName: catalog?.GetHeroName(p.HeroId),
                    Hp: p.Hp,
                    MaxHp: p.MaxHp,
                    Gold: p.Gold,
                    Attack: p.Attack,
                    Defense: p.Defense,
                    HandKnown: known,
                    HandCount: h?.Count,
                    HandReason: h?.Reason,
                    Cards: known ? MapCards(h!.Cards, catalog) : []);
            })
            .ToArray();

        return new SpectatorSnapshotDto(
            Mode: "pve",
            OfficialSpectating: true,
            Status: "ready",
            Reason: null,
            SampledUtc: DateTime.UtcNow,
            RoomId: roomId.ToString(CultureInfo.InvariantCulture),
            PlayerId: focusPlayerId.ToString(CultureInfo.InvariantCulture),
            HandCount: focusHand?.Count,
            Cards: focusKnown ? MapCards(focusHand!.Cards, catalog) : [],
            Players: playerDtos);
    }

    private static CardDto[] MapCards(RawCard[] rawCards, SpectatorCatalog? catalog)
    {
        if (rawCards.Length == 0) return [];
        var result = new CardDto[rawCards.Length];
        for (int i = 0; i < rawCards.Length; i++)
        {
            var c = rawCards[i];
            if (catalog is not null && catalog.TryGetCard(c.CardId, out var meta))
            {
                result[i] = new CardDto(
                    CardUid: c.CardUid,
                    CardId: c.CardId,
                    PurifyNum: c.PurifyNum,
                    IsTemp: c.IsTemp,
                    BattleCost: c.BattleCost < 0 ? meta.BaseCost : c.BattleCost,
                    Name: meta.Name,
                    Description: meta.Description,
                    BaseCost: meta.BaseCost);
            }
            else
            {
                result[i] = new CardDto(c.CardUid, c.CardId, c.PurifyNum, c.IsTemp, c.BattleCost, null, null, null);
            }
        }
        return result;
    }

    private static RawCard[]? ParseCards(object[] values)
    {
        var list = new List<RawCard>(values.Length);
        var seen = new HashSet<int>(values.Length);
        foreach (var card in values)
        {
            int uid = (int)ToLong(ProtocolMessages.Get(card, "UniqueId"));
            int id = (int)ToLong(ProtocolMessages.Get(card, "CardId"));
            if (uid <= 0 || id <= 0 || !seen.Add(uid)) return null;
            list.Add(new RawCard(
                CardUid: uid,
                CardId: id,
                PurifyNum: (int)ToLong(ProtocolMessages.Get(card, "PurifyNum")),
                IsTemp: ProtocolMessages.Get(card, "IsTemp") is true,
                BattleCost: (int)ToLong(ProtocolMessages.Get(card, "BattleCost"))));
        }
        return list.ToArray();
    }

    private async Task RunHeartbeatAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), lifetime.Token).ConfigureAwait(false);
                if (!IsHealthy) return;
                await CallRpcAsync(ProtocolMessages.CmdHeartbeat, "HeartbeatC2S",
                    new Dictionary<string, object?> { ["Client"] = Environment.TickCount64 }, lifetime.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch
        {
            lock (stateGate) authenticated = false;
        }
    }

    private static object[] ReadList(object message, string key)
    {
        if (ProtocolMessages.Get(message, key) is not IEnumerable list)
            throw new InvalidDataException("Missing authoritative list " + key);
        return list.Cast<object>().ToArray();
    }

    private static int? ToOptionalInt(object message, string key)
    {
        var v = ProtocolMessages.TryGet(message, key);
        return v is null ? null : (int)ToLong(v);
    }

    private static long ToLong(object? value) =>
        value is null ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);

    /// <summary>
    /// Validates ConnectC2S authentication channel (China or Abroad; rejects Dev/unknown/mismatched region)
    /// and extracts JWT expiration time when present (international MaxSDK Sid is a ~1h HS256 JWT).
    /// </summary>
    public static (string Region, DateTime? TokenExpiresUtc) InspectCredential(
        ProtocolMessages protocol,
        AuthHandoff auth,
        byte[]? decodedBytes = null)
    {
        var requestBytes = decodedBytes ?? Convert.FromBase64String(auth.ConnectRequestBase64);
        var loginMsg = protocol.Parse("party.protocol.ConnectC2S", requestBytes);
        var region = ResolveLoginRegion(loginMsg)
            ?? throw new InvalidOperationException("Only normal China or Abroad channel authentication is accepted.");

        if (SpectatorRegion.TryNormalizeCredentialField(auth.Region, out var declared) &&
            declared.Length > 0 &&
            !string.Equals(declared, region, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Credential region '{declared}' does not match ConnectC2S auth '{region}'.");
        }

        return (region, ExtractTokenExpiry(loginMsg));
    }

    public static string? ResolveLoginRegion(object? loginMsg)
    {
        if (loginMsg is null) return null;
        var authKind = ProtocolMessages.Get(loginMsg, "Auth")?.ToString();
        if (authKind is not ("China" or "Abroad")) return null;
        if (ProtocolMessages.Get(loginMsg, authKind) is null || ProtocolMessages.Get(loginMsg, "Dev") is not null)
            return null;
        return authKind == "China" ? SpectatorRegion.China : SpectatorRegion.Abroad;
    }

    public static DateTime? ExtractTokenExpiry(object? loginMsg)
    {
        if (loginMsg is null) return null;
        foreach (var holderName in new[] { "Abroad", "China" })
        {
            var holder = ProtocolMessages.Get(loginMsg, holderName);
            if (holder is null) continue;
            var sid = ProtocolMessages.TryGet(holder, "Sid")?.ToString();
            if (TryParseJwtExpiry(sid) is { } exp) return exp;
        }
        return null;
    }

    public static DateTime? TryParseJwtExpiry(string? token)
    {
        var parts = token?.Split('.');
        if (parts is not { Length: 3 } || parts[1].Length is 0 or > 4096) return null;
        try
        {
            var text = parts[1].Replace('-', '+').Replace('_', '/');
            text = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
            using var payload = JsonDocument.Parse(Convert.FromBase64String(text));
            if (payload.RootElement.TryGetProperty("exp", out var value) &&
                value.TryGetInt64(out var seconds) &&
                seconds is > 0 and <= 253402300799)
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            }
        }
        catch
        {
            // Opaque session strings (e.g. CN China.Sid) are not JWTs and carry no embedded expiry.
        }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        if (tcp is not null) await tcp.DisposeAsync().ConfigureAwait(false);
        try { await heartbeatTask.ConfigureAwait(false); } catch { /* ignore */ }
        lifetime.Dispose();
    }
}
