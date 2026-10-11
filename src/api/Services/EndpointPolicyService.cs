using System.Text.Json;
namespace StandaloneSpectator.Services;

public sealed record EndpointPolicy(string Path, string Method, bool Enabled = true, int StatusCode = 503, string Message = "接口暂时维护，请稍后重试。");
public sealed class EndpointPolicyService
{
    readonly object gate = new();
    readonly string? filePath;
    Dictionary<(string Path, string Method), EndpointPolicy> rules;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public EndpointPolicyService(string? filePath)
    {
        this.filePath = filePath;
        rules = new[] { new EndpointPolicy("/query", "GET"), new EndpointPolicy("/query", "POST"), new EndpointPolicy("/health", "GET"), new EndpointPolicy("/status", "GET"), new EndpointPolicy("/auth/import", "POST") }.ToDictionary(r => (r.Path, r.Method));
        if (filePath != null && File.Exists(filePath))
            foreach (var rule in JsonSerializer.Deserialize<EndpointPolicy[]>(File.ReadAllText(filePath), Json) ?? [])
            { var valid = Validate(rule); rules[(valid.Path, valid.Method)] = valid; }
    }
    public IReadOnlyList<EndpointPolicy> GetAll() { lock (gate) return rules.Values.ToArray(); }
    EndpointPolicy Validate(EndpointPolicy value)
    {
        string path = (value.Path ?? "").TrimEnd('/').ToLowerInvariant(), method = (value.Method ?? "").ToUpperInvariant();
        if (!rules.ContainsKey((path, method))) throw new ArgumentException("此接口不可配置开关。");
        // Only error statuses: 204/304 cannot carry a message and redirects need a Location contract.
        if (value.StatusCode is < 400 or > 599) throw new ArgumentException("关闭响应状态码必须为 400..599。");
        string message = (value.Message ?? "").Trim();
        if (message.Length is < 1 or > 500 || message.Any(char.IsControl)) throw new ArgumentException("消息必须为 1..500 字且不含控制字符。");
        return value with { Path = path, Method = method, Message = message };
    }
    public void Save(EndpointPolicy value)
    {
        lock (gate)
        {
            var rule = Validate(value);
            var updated = new Dictionary<(string, string), EndpointPolicy>(rules) { [(rule.Path, rule.Method)] = rule };
            if (filePath != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
                File.WriteAllText(filePath + ".tmp", JsonSerializer.Serialize(updated.Values.ToArray(), Json));
                File.Move(filePath + ".tmp", filePath, true);
            }
            rules = updated;
        }
    }
    public EndpointPolicy? FindDisabled(string path, string method)
    {
        lock (gate) return rules.TryGetValue((path.TrimEnd('/').ToLowerInvariant(), method.ToUpperInvariant()), out var rule) && !rule.Enabled ? rule : null;
    }
}
