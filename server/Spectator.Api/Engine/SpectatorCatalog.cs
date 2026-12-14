using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectator.Shared.Storage;

namespace Spectator.Api.Engine;

public readonly record struct CardMeta(string Name, string Description, int BaseCost);

/// <summary>
/// In-memory lookup for Card and Character names/descriptions decoded directly from game config .bin files.
/// Used directly when constructing strongly-typed DTOs (eliminates JsonNode round-tripping).
/// </summary>
public sealed partial class SpectatorCatalog
{
    private readonly Dictionary<int, CardMeta> cards = new();
    private readonly Dictionary<int, string> heroes = new();

    public int CardCount => cards.Count;
    public int HeroCount => heroes.Count;

    public SpectatorCatalog(ProtocolMessages protocol, IOptions<SpectatorOptions> options, ILogger<SpectatorCatalog> logger)
    {
        var dir = options.Value.ConfigDirectory;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            logger.LogWarning("Config directory '{Dir}' not found; card/hero names will fall back to IDs.", dir);
            return;
        }

        try
        {
            LoadFromDirectory(protocol, dir);
            logger.LogInformation("Loaded spectator catalog: {Cards} cards, {Heroes} heroes.", cards.Count, heroes.Count);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load spectator catalog from '{Dir}'.", dir);
        }
    }

    public SpectatorCatalog(ProtocolMessages protocol, string configDirectory)
    {
        LoadFromDirectory(protocol, configDirectory);
    }

    public bool TryGetCard(int cardId, out CardMeta meta) => cards.TryGetValue(cardId, out meta);
    public string? GetHeroName(int? heroId) => heroId.HasValue && heroes.TryGetValue(heroId.Value, out var name) ? name : null;

    private void LoadFromDirectory(ProtocolMessages protocol, string dir)
    {
        Dictionary<int, string> ReadLocals(string file, string type)
        {
            var path = Path.Combine(dir, file);
            var map = new Dictionary<int, string>();
            if (!File.Exists(path)) return map;
            var message = protocol.Parse(type, File.ReadAllBytes(path));
            foreach (var item in ProtocolMessages.Enumerable(message, "Locals"))
            {
                map[ToInt(ProtocolMessages.Get(item, "Id"))] = CleanText(ProtocolMessages.Get(item, "Simplified") as string ?? "");
            }
            return map;
        }

        var cardTexts = ReadLocals("STRCard.bin", "STRCardConfigure");
        var cardBin = Path.Combine(dir, "Card.bin");
        if (File.Exists(cardBin))
        {
            foreach (var c in ProtocolMessages.Enumerable(protocol.Parse("CardConfigure", File.ReadAllBytes(cardBin)), "Infos"))
            {
                int id = ToInt(ProtocolMessages.Get(c, "Id"));
                cards[id] = new CardMeta(
                    Name: cardTexts.GetValueOrDefault(ToInt(ProtocolMessages.Get(c, "NameID")), $"卡牌 {id}"),
                    Description: cardTexts.GetValueOrDefault(ToInt(ProtocolMessages.Get(c, "DescId")), ""),
                    BaseCost: ToInt(ProtocolMessages.Get(c, "Cost")));
            }
        }

        var heroTexts = ReadLocals("STRCharacter.bin", "STRCharacterConfigure");
        var charBin = Path.Combine(dir, "Character.bin");
        if (File.Exists(charBin))
        {
            foreach (var h in ProtocolMessages.Enumerable(protocol.Parse("CharacterConfigure", File.ReadAllBytes(charBin)), "Infos"))
            {
                int id = ToInt(ProtocolMessages.Get(h, "Id"));
                heroes[id] = heroTexts.GetValueOrDefault(ToInt(ProtocolMessages.Get(h, "NameID")), $"角色 {id}");
            }
        }
    }

    private static int ToInt(object? value) => value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static string CleanText(string value) =>
        RichTextRegex().Replace(value.Replace("\\n", "\n"), "").Trim();

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex RichTextRegex();
}
