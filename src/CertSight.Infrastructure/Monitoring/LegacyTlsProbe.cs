using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CertSight.Core.Monitoring;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Tests whether a server still accepts TLS 1.0 or TLS 1.1. The ClientHello is written by hand and only the ServerHello
/// version is read: the result does not depend on the protocols allowed by the OpenSSL library of the image, which
/// refuses these versions. No key exchange is completed.
/// </summary>
internal static class LegacyTlsProbe
{
    private static readonly (string Name, byte Minor)[] _versions = [("TLS 1.0", 1), ("TLS 1.1", 2)];

    // ECDHE and RSA suites with AES-CBC and 3DES, as offered by TLS 1.0/1.1 clients.
    private static readonly ushort[] _cipherSuites = [0xC013, 0xC014, 0xC009, 0xC00A, 0x002F, 0x0035, 0x0033, 0x0039, 0x000A];

    public static async Task<IReadOnlyList<string>> AcceptedProtocolsAsync(
        string hostname, IPAddress address, int port, TlsMode mode, CancellationToken cancellationToken)
    {
        var accepted = new List<string>();
        foreach (var (name, minor) in _versions)
        {
            if (await AcceptsAsync(hostname, address, port, mode, minor, cancellationToken))
            {
                accepted.Add(name);
            }
        }

        return accepted;
    }

    private static async Task<bool> AcceptsAsync(
        string hostname, IPAddress address, int port, TlsMode mode, byte minor, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, cancellationToken);
            var stream = client.GetStream();
            if (mode == TlsMode.SmtpStartTls)
            {
                await SmtpStartTls.NegotiateAsync(stream, cancellationToken);
            }

            await stream.WriteAsync(ClientHello(hostname, minor), cancellationToken);
            var header = new byte[5];
            await stream.ReadExactlyAsync(header, cancellationToken);
            if (header[0] != 0x16)
            {
                return false;
            }

            // Handshake header (type, 3-byte length) followed by the version chosen by the server.
            var hello = new byte[6];
            await stream.ReadExactlyAsync(hello, cancellationToken);
            return hello[0] == 0x02 && hello[4] == 0x03 && hello[5] == minor;
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or EndOfStreamException)
        {
            return false;
        }
    }

    internal static byte[] ClientHello(string hostname, byte minor)
    {
        var name = Encoding.ASCII.GetBytes(hostname);
        var extensions = new List<byte>();
        Extension(extensions, 0x0000, [.. U16(name.Length + 3), 0x00, .. U16(name.Length), .. name]);
        Extension(extensions, 0x000A, [.. U16(6), 0x00, 0x1D, 0x00, 0x17, 0x00, 0x18]);
        Extension(extensions, 0x000B, [0x01, 0x00]);
        Extension(extensions, 0xFF01, [0x00]);

        var body = new List<byte> { 0x03, minor };
        body.AddRange(RandomBytes());
        body.Add(0x00);
        body.AddRange(U16(_cipherSuites.Length * 2));
        foreach (var suite in _cipherSuites)
        {
            body.AddRange(U16(suite));
        }

        body.AddRange([0x01, 0x00]);
        body.AddRange(U16(extensions.Count));
        body.AddRange(extensions);

        byte[] handshake = [0x01, (byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count, .. body];
        return [0x16, 0x03, 0x01, .. U16(handshake.Length), .. handshake];
    }

    private static void Extension(List<byte> target, int type, byte[] data)
    {
        target.AddRange(U16(type));
        target.AddRange(U16(data.Length));
        target.AddRange(data);
    }

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] RandomBytes() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
}
