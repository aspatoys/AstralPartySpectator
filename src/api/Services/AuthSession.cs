using System.Text.Json;

namespace StandaloneSpectator.Services;

/// <summary>Holds the current handoff for status and one-shot queries.</summary>
public sealed class AuthSession
{
    private readonly CredentialStore? credentialStore;
    private readonly string handoffDirectory;
    private readonly SemaphoreSlim authGate = new(1, 1);
    private AuthHandoff? loadedAuth;

    public AuthSession(CredentialStore? credentialStore, string handoffDirectory)
    {
        this.credentialStore = credentialStore;
        this.handoffDirectory = handoffDirectory;
        loadedAuth = credentialStore?.Exists == true ? credentialStore.Load() : null;
    }

    public AuthHandoff? LoadedAuth => Volatile.Read(ref loadedAuth);

    public async Task ImportAsync(CancellationToken cancellationToken)
    {
        await authGate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(handoffDirectory);
            string requestPath = Path.Combine(handoffDirectory, "request.json"),
                responsePath = Path.Combine(handoffDirectory, "response.json");
            if (File.Exists(requestPath) || File.Exists(responsePath))
                throw new InvalidOperationException("Existing handoff must be inspected before use.");

            string nonce = Guid.NewGuid().ToString("N"), temp = requestPath + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new { nonce }), cancellationToken);
            File.Move(temp, requestPath);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                while (!deadline.IsCancellationRequested)
                {
                    if (File.Exists(responsePath))
                    {
                        var bytes = await File.ReadAllBytesAsync(responsePath, deadline.Token);
                        if (bytes.Length > 65536) throw new InvalidDataException("Handoff too large");
                        var handoff = JsonSerializer.Deserialize<AuthHandoff>(bytes,
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                            ?? throw new InvalidDataException("Handoff missing");
                        if (handoff.Nonce != nonce) throw new InvalidDataException("Nonce mismatch");
                        var age = DateTime.UtcNow - handoff.CapturedUtc.ToUniversalTime();
                        if (age < TimeSpan.FromSeconds(-2) || age > TimeSpan.FromSeconds(30) ||
                            handoff.Port < 1 || handoff.Port > 65535 ||
                            string.IsNullOrWhiteSpace(handoff.Host) ||
                            string.IsNullOrEmpty(handoff.ConnectRequestBase64))
                            throw new InvalidDataException("Handoff unavailable");
                        if (handoff.ProtocolVersion1 is < 0 or > 255 ||
                            handoff.ProtocolVersion2 is < 0 or > 255 ||
                            handoff.ProtocolVersion3 is < 0 or > 255)
                            throw new InvalidDataException("Invalid resource version");

                        credentialStore?.Save(handoff);
                        Volatile.Write(ref loadedAuth, handoff);
                        File.Delete(responsePath);
                        Array.Clear(bytes);
                        return;
                    }
                    await Task.Delay(200, deadline.Token);
                }
                throw new TimeoutException("Handoff not ready");
            }
            finally
            {
                if (File.Exists(requestPath)) File.Delete(requestPath);
            }
        }
        finally
        {
            authGate.Release();
        }
    }
}
