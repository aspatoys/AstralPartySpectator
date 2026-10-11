using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace StandaloneSpectator.Services;

/// <summary>
/// Bounded, process-local sessions. Logout removes the ticket; restarts revoke all sessions.
/// Tickets are copied through the framework serializer so callers cannot mutate stored state.
/// </summary>
public sealed class AdminTicketStore(TimeProvider clock) : ITicketStore
{
    public const int Capacity = 1024;
    readonly object gate = new();
    readonly Dictionary<string, Entry> tickets = new(StringComparer.Ordinal);
    sealed record Entry(byte[] Ticket, DateTimeOffset ExpiresUtc);

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var expiredKey in tickets.Where(pair => pair.Value.ExpiresUtc <= now).Select(pair => pair.Key).ToArray())
                tickets.Remove(expiredKey);
            if (tickets.Count >= Capacity)
                throw new InvalidOperationException("Administrator session capacity reached.");
            var expires = ticket.Properties.ExpiresUtc ?? now + AdminAuthentication.SessionLifetime;
            if (expires > now + AdminAuthentication.SessionLifetime) expires = now + AdminAuthentication.SessionLifetime;
            if (expires <= now) throw new InvalidOperationException("Cannot store an expired administrator session.");
            string key;
            do { key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); } while (tickets.ContainsKey(key));
            tickets.Add(key, new Entry(TicketSerializer.Default.Serialize(ticket), expires));
            return Task.FromResult(key);
        }
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        lock (gate)
        {
            // Never recreate a revoked session or extend its original absolute lifetime.
            if (tickets.TryGetValue(key, out var entry))
            {
                var expires = ticket.Properties.ExpiresUtc is { } requested && requested < entry.ExpiresUtc
                    ? requested : entry.ExpiresUtc;
                if (expires <= clock.GetUtcNow()) tickets.Remove(key);
                else tickets[key] = new Entry(TicketSerializer.Default.Serialize(ticket), expires);
            }
        }
        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        lock (gate)
        {
            if (!tickets.TryGetValue(key, out var entry)) return Task.FromResult<AuthenticationTicket?>(null);
            if (entry.ExpiresUtc <= clock.GetUtcNow())
            {
                tickets.Remove(key);
                return Task.FromResult<AuthenticationTicket?>(null);
            }
            return Task.FromResult(TicketSerializer.Default.Deserialize(entry.Ticket));
        }
    }

    public Task RemoveAsync(string key)
    {
        lock (gate) tickets.Remove(key);
        return Task.CompletedTask;
    }
}
