using System.Net;
using System.Net.Sockets;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>Anti-SSRF guard (docs/security.md §3): resolves a host and refuses private and reserved addresses.</summary>
public static class NetworkGuard
{
    /// <returns>The validated address to connect to, so the connection cannot be redirected by a second DNS answer.</returns>
    public static async Task<IPAddress> ResolveAsync(string hostname, bool allowPrivateAddresses, CancellationToken cancellationToken) =>
        (await ResolveAllAsync(hostname, allowPrivateAddresses, cancellationToken))[0];

    /// <returns>Every allowed address, IPv4 first, without duplicates. Private and reserved addresses are dropped.</returns>
    public static async Task<IReadOnlyList<IPAddress>> ResolveAllAsync(string hostname, bool allowPrivateAddresses, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(hostname, cancellationToken);
        if (addresses.Length == 0)
        {
            throw new InvalidOperationException("Le nom d'hôte ne se résout vers aucune adresse.");
        }

        var allowed = addresses.Where(a => allowPrivateAddresses || IsPublic(a)).ToList();
        if (allowed.Count == 0)
        {
            throw new InvalidOperationException("Le nom d'hôte se résout vers une adresse privée ou réservée : contrôle refusé.");
        }

        return [.. allowed.Distinct().OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)];
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(b[0] is 0 or 10 or 127
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && b[1] is 18 or 19)
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                || (b[0] == 203 && b[1] == 0 && b[2] == 113)
                || b[0] >= 224);
        }

        return !((b[0] & 0xE0) != 0x20
            || (b[0] == 0x20 && b[1] == 0x01 && (b[2] & 0xFE) == 0)
            || (b[0] == 0x20 && b[1] == 0x02)
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8));
    }
}
