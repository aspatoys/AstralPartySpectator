using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StandaloneSpectator;

public sealed class SpectatorCatalog
{
    readonly Dictionary<int,(string Name,string Description,int Cost)> cards=new();
    readonly Dictionary<int,string> heroes=new();
    readonly Dictionary<int,(string Name,string Description,string Condition,int Param,int Icon)> achievements=new();
    public SpectatorCatalog(ProtocolMessages p,string dataPath)
    {
        Dictionary<int,string> Local(string file,string type)
        {
            var result=new Dictionary<int,string>();var message=p.Parse(type,File.ReadAllBytes(Path.Combine(dataPath,file)));
            foreach(var item in ProtocolMessages.Enumerable(message,"Locals"))
                result[N(ProtocolMessages.Get(item,"Id"))]=Clean(ProtocolMessages.Get(item,"Simplified") as string??"");
            return result;
        }
        var texts=Local("STRCard.bin","STRCardConfigure");
        foreach(var c in ProtocolMessages.Enumerable(p.Parse("CardConfigure",File.ReadAllBytes(Path.Combine(dataPath,"Card.bin"))),"Infos"))
        {
            int id=N(ProtocolMessages.Get(c,"Id"));
            cards[id]=(texts.GetValueOrDefault(N(ProtocolMessages.Get(c,"NameID")),"卡牌 "+id),texts.GetValueOrDefault(N(ProtocolMessages.Get(c,"DescId")),""),N(ProtocolMessages.Get(c,"Cost")));
        }
        var names=Local("STRCharacter.bin","STRCharacterConfigure");
        foreach(var h in ProtocolMessages.Enumerable(p.Parse("CharacterConfigure",File.ReadAllBytes(Path.Combine(dataPath,"Character.bin"))),"Infos"))
        {int id=N(ProtocolMessages.Get(h,"Id"));heroes[id]=names.GetValueOrDefault(N(ProtocolMessages.Get(h,"NameID")),"角色 "+id);}
        var achieveTexts=Local("STRAchieve.bin","STRAchieveConfigure");
        foreach(var a in ProtocolMessages.Enumerable(p.Parse("AchieveConfigure",File.ReadAllBytes(Path.Combine(dataPath,"Achieve.bin"))),"Globals"))
        {
            int id=N(ProtocolMessages.Get(a,"Id"));
            achievements[id]=(achieveTexts.GetValueOrDefault(N(ProtocolMessages.Get(a,"NameID")),"成就 "+id),achieveTexts.GetValueOrDefault(N(ProtocolMessages.Get(a,"DescId")),""),ProtocolMessages.Get(a,"ConditionType")?.ToString()??"",N(ProtocolMessages.Get(a,"Param")),N(ProtocolMessages.Get(a,"Icon")));
        }
    }
    public JsonNode Enrich(object snapshot)
    {
        var node=JsonSerializer.SerializeToNode(snapshot)!;
        void Cards(JsonNode? list)
        {
            if(list is not JsonArray items)return;
            foreach(var card in items)
            {
                if(card==null)continue;int id=card["cardId"]!.GetValue<int>();
                if(cards.TryGetValue(id,out var info))
                {card["name"]=info.Name;card["description"]=info.Description;card["baseCost"]=info.Cost;if(card["battleCost"]!.GetValue<int>()<0)card["battleCost"]=info.Cost;}
            }
        }
        Cards(node["cards"]);
        if(node["players"] is JsonArray players)foreach(var player in players)
        {if(player==null)continue;Cards(player["cards"]);if(player["heroId"] is JsonValue value&&value.TryGetValue<int>(out int id)&&heroes.TryGetValue(id,out var name))player["heroName"]=name;}
        return node;
    }
    public JsonNode EnrichPlayer(object profile)
    {
        var node=JsonSerializer.SerializeToNode(profile)!;
        if(node["showcase"] is not JsonObject show)return node;
        if(show["statistics"] is JsonObject stats&&stats["favoriteHeroId"] is JsonValue favorite&&favorite.TryGetValue<int>(out int heroId))
            stats["favoriteHeroName"]=heroes.TryGetValue(heroId,out var name)?name:"角色 "+heroId;
        if(show["achievementIds"] is JsonArray ids)
        {
            var items=new JsonArray();
            var names=new JsonArray();
            foreach(var idNode in ids)
            {
                if(idNode==null)continue;
                int id=idNode.GetValue<int>();
                if(achievements.TryGetValue(id,out var info))
                {
                    items.Add(new JsonObject{{"id",id},{"name",info.Name},{"description",info.Description},{"icon",info.Icon},{"conditionType",info.Condition},{"param",info.Param}});
                    names.Add(info.Name);
                }
                else
                {
                    items.Add(new JsonObject{{"id",id},{"name","成就 "+id}});
                    names.Add("成就 "+id);
                }
            }
            show["achievements"]=items;
            show["achievementNames"]=names;
        }
        foreach(var field in new[]{"recentMatches","replayRecords"})
        {
            if(show[field] is not JsonArray records)continue;
            foreach(var record in records)
                if(record is JsonObject item&&item["heroId"] is JsonValue value&&value.TryGetValue<int>(out heroId))
                    item["heroName"]=heroes.TryGetValue(heroId,out var heroName)?heroName:"角色 "+heroId;
        }
        if(show["matchDetails"] is JsonArray details)foreach(var detail in details)
        {
            if(detail is not JsonObject entry||entry["participants"] is not JsonArray participants)continue;
            foreach(var person in participants)
                if(person is JsonObject participant&&participant["heroId"] is JsonValue value&&value.TryGetValue<int>(out heroId))
                    participant["heroName"]=heroes.TryGetValue(heroId,out var heroName)?heroName:"角色 "+heroId;
        }
        return node;
    }
    static int N(object? v)=>v==null?0:Convert.ToInt32(v,CultureInfo.InvariantCulture);
    static string Clean(string text)=>System.Net.WebUtility.HtmlDecode(Regex.Replace(text,"<[^>]*>",""));
}
