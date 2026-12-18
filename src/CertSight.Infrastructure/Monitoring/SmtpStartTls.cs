using System.Text;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>Minimal SMTP dialogue that upgrades a connection with <c>STARTTLS</c> (RFC 3207). Lines and replies are bounded.</summary>
internal static class SmtpStartTls
{
    private const int MaxLineLength = 1000;
    private const int MaxReplyLines = 50;

    public static async Task NegotiateAsync(Stream stream, CancellationToken cancellationToken)
    {
        await ExpectAsync(stream, "220", cancellationToken);
        await WriteAsync(stream, "EHLO certsight.invalid", cancellationToken);
        var capabilities = await ExpectAsync(stream, "250", cancellationToken);
        if (!capabilities.Any(line => line.Length >= 12 && line[4..].StartsWith("STARTTLS", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Le serveur SMTP ne propose pas STARTTLS.");
        }

        await WriteAsync(stream, "STARTTLS", cancellationToken);
        await ExpectAsync(stream, "220", cancellationToken);
    }

    private static async Task WriteAsync(Stream stream, string command, CancellationToken cancellationToken) =>
        await stream.WriteAsync(Encoding.ASCII.GetBytes(command + "\r\n"), cancellationToken);

    /// <returns>Every line of the reply; throws when its code differs from <paramref name="code"/>.</returns>
    private static async Task<List<string>> ExpectAsync(Stream stream, string code, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        while (lines.Count < MaxReplyLines)
        {
            var line = await ReadLineAsync(stream, cancellationToken);
            if (line.Length < 3 || !line.StartsWith(code, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Réponse SMTP inattendue : {Printable(line)}");
            }

            lines.Add(line);
            if (line.Length == 3 || line[3] != '-')
            {
                return lines;
            }
        }

        throw new InvalidOperationException("Réponse SMTP trop longue.");
    }

    /// <summary>Reads byte by byte so that no TLS byte following the reply is consumed.</summary>
    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        var line = new StringBuilder();
        while (line.Length <= MaxLineLength)
        {
            if (await stream.ReadAsync(buffer, cancellationToken) == 0)
            {
                throw new InvalidOperationException("Le serveur SMTP a fermé la connexion.");
            }

            if (buffer[0] == '\n')
            {
                return line.ToString().TrimEnd('\r');
            }

            line.Append((char)buffer[0]);
        }

        throw new InvalidOperationException("Ligne SMTP trop longue.");
    }

    private static string Printable(string line)
    {
        var text = new string([.. line.Take(100).Select(c => char.IsControl(c) || c > '~' ? '?' : c)]);
        return text.Length == 0 ? "(vide)" : text;
    }
}
