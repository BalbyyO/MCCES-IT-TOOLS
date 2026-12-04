using System.Net;
using System.Text.RegularExpressions;

namespace Workbench.Core.Validation;

/// <summary>
/// Validates domain controller, Exchange, and CUCM host FQDNs against SSRF, loopback,
/// IP-literal, link-local metadata, and URL-delimiter injection patterns.
/// </summary>
public static partial class EndpointValidator
{
    private static readonly char[] DisallowedUrlChars = ['/', '\\', ':', '@', '?', '#', ' ', '\t', '\r', '\n'];

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)*\.[A-Za-z][A-Za-z0-9\-]{1,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex MultiLabelFqdnRegex();

    public static bool TryValidateFqdn(string? candidate, out string error)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            error = "Endpoint FQDN cannot be empty.";
            return false;
        }

        var trimmed = candidate.Trim();
        if (trimmed.Length > 253)
        {
            error = $"Endpoint FQDN '{trimmed}' exceeds the 253-character DNS limit.";
            return false;
        }

        if (trimmed.IndexOfAny(DisallowedUrlChars) >= 0)
        {
            error = $"Endpoint FQDN '{trimmed}' contains disallowed URL or whitespace characters.";
            return false;
        }

        if (IPAddress.TryParse(trimmed, out _))
        {
            error = $"Endpoint '{trimmed}' cannot be an IP literal; specify a trusted DNS FQDN.";
            return false;
        }

        if (trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            error = $"Endpoint FQDN '{trimmed}' targets a loopback or mDNS local zone, which is blocked.";
            return false;
        }

        if (!MultiLabelFqdnRegex().IsMatch(trimmed))
        {
            error = $"Endpoint FQDN '{trimmed}' is not a valid multi-label DNS FQDN.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
