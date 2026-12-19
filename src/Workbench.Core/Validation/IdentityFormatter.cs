using System.Globalization;
using System.Text;
using Workbench.Contracts.Config;

namespace Workbench.Core.Validation;

/// <summary>
/// Normalizes and formats DoD/Gov Active Directory identity attributes and workstation computer names.
/// </summary>
public static class IdentityFormatter
{
    private static readonly NamingRulesConfig DefaultRules = new();

    /// <summary>
    /// Normalizes text to Title Case across spaces, hyphens, and apostrophes (handling ALL-CAPS inputs cleanly).
    /// </summary>
    public static string NormalizeTitleCase(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var trimmed = input.Trim();
        var sb = new StringBuilder(trimmed.Length);
        var capitalizeNext = true;
        var lastWasSpace = false;

        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                    capitalizeNext = true;
                }
                continue;
            }

            lastWasSpace = false;
            if (ch is '-' or '\'')
            {
                sb.Append(ch);
                capitalizeNext = true;
                continue;
            }

            if (char.IsLetter(ch))
            {
                sb.Append(capitalizeNext
                    ? char.ToUpper(ch, CultureInfo.InvariantCulture)
                    : char.ToLower(ch, CultureInfo.InvariantCulture));
                capitalizeNext = false;
            }
            else
            {
                sb.Append(ch);
                capitalizeNext = false;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Formats DisplayName as <c>{LastName} {Rank} {FirstName}</c> (or <c>{LastName} {FirstName}</c> when rank is empty).
    /// </summary>
    public static string FormatDisplayName(string lastName, string? rank, string firstName)
    {
        var normalizedLast = NormalizeTitleCase(lastName);
        var normalizedFirst = NormalizeTitleCase(firstName);

        if (string.IsNullOrWhiteSpace(normalizedLast))
        {
            throw new ArgumentException("Last name cannot be empty.", nameof(lastName));
        }

        if (string.IsNullOrWhiteSpace(normalizedFirst))
        {
            throw new ArgumentException("First name cannot be empty.", nameof(firstName));
        }

        if (string.IsNullOrWhiteSpace(rank))
        {
            return $"{normalizedLast} {normalizedFirst}";
        }

        var formattedRank = FormatRank(rank);
        return $"{normalizedLast} {formattedRank} {normalizedFirst}";
    }

    /// <summary>
    /// Builds a UPN based on <see cref="NamingRulesConfig.UpnFormatMode"/>:
    /// <c>DodAffiliationCode</c> (<c>{EDIPI}{117274|117272}@{UpnDomain}</c>) or
    /// <c>EnterpriseEmployeeId</c> (<c>{EmployeeID}@{UpnDomain}</c>).
    /// </summary>
    public static string FormatUpn(string edipi, PersonnelComponent component, NamingRulesConfig? rules = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(edipi);
        var cleanId = edipi.Trim();
        var cfg = rules ?? DefaultRules;
        var domain = string.IsNullOrWhiteSpace(cfg.UpnDomain)
            ? (string.Equals(cfg.UpnFormatMode, "EnterpriseEmployeeId", StringComparison.OrdinalIgnoreCase) ? "corp.example.local" : "mil")
            : cfg.UpnDomain.Trim().TrimStart('@');

        if (string.Equals(cfg.UpnFormatMode, "EnterpriseEmployeeId", StringComparison.OrdinalIgnoreCase))
        {
            if (cleanId.Length is < 3 or > 32 || !cleanId.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-'))
            {
                throw new ArgumentException("Employee ID must be 3-32 alphanumeric characters (., _, - allowed).", nameof(edipi));
            }

            return $"{cleanId}@{domain}";
        }

        if (cleanEdipiIsInvalid(cleanId))
        {
            throw new ArgumentException("EDIPI must be exactly 10 ASCII digits.", nameof(edipi));
        }

        var affiliationCode = component switch
        {
            PersonnelComponent.Active or PersonnelComponent.Reserve => cfg.ActiveReserveAffiliationCode,
            PersonnelComponent.Civilian => cfg.CivilianAffiliationCode,
            _ => throw new ArgumentOutOfRangeException(nameof(component))
        };

        return $"{cleanId}{affiliationCode}@{domain}";
    }

    private static bool cleanEdipiIsInvalid(string cleanId)
        => cleanId.Length != 10 || !cleanId.All(char.IsAsciiDigit);

    /// <summary>
    /// Builds a sanitized lowercase <c>sAMAccountName</c> (<c>{first}.{last}</c>, max 20 chars)
    /// with collision-safe numeric suffixing that preserves the maximum length limit.
    /// </summary>
    public static string FormatSamAccountName(
        string firstName,
        string lastName,
        IEnumerable<string>? existingSamAccountNames,
        NamingRulesConfig? rules = null)
    {
        if (existingSamAccountNames is null)
        {
            return FormatSamAccountName(firstName, lastName, (Func<string, bool>?)null, rules);
        }

        var existingSet = new HashSet<string>(existingSamAccountNames, StringComparer.OrdinalIgnoreCase);
        return FormatSamAccountName(firstName, lastName, candidate => existingSet.Contains(candidate), rules);
    }

    /// <summary>
    /// Builds a sanitized lowercase <c>sAMAccountName</c> (<c>{first}.{last}</c>, max 20 chars)
    /// with collision-safe numeric suffixing that preserves the maximum length limit.
    /// </summary>
    public static string FormatSamAccountName(
        string firstName,
        string lastName,
        Func<string, bool>? existsCheck = null,
        NamingRulesConfig? rules = null)
    {
        var cfg = rules ?? DefaultRules;
        var maxLen = cfg.MaxSamAccountNameLength > 0 ? cfg.MaxSamAccountNameLength : 20;

        var cleanFirst = StripToAsciiAlphanumericLower(firstName);
        var cleanLast = StripToAsciiAlphanumericLower(lastName);

        if (string.IsNullOrEmpty(cleanFirst) && string.IsNullOrEmpty(cleanLast))
        {
            throw new ArgumentException("First name and last name produced an empty sAMAccountName.");
        }

        var rawBase = !string.IsNullOrEmpty(cleanFirst) && !string.IsNullOrEmpty(cleanLast)
            ? $"{cleanFirst}.{cleanLast}"
            : $"{cleanFirst}{cleanLast}";

        var initialCandidate = TruncateAndTrimDot(rawBase, maxLen);
        if (existsCheck is null || !existsCheck(initialCandidate))
        {
            return initialCandidate;
        }

        for (var suffixNum = 1; suffixNum < 1_000_000; suffixNum++)
        {
            var suffix = suffixNum.ToString(CultureInfo.InvariantCulture);
            if (suffix.Length >= maxLen)
            {
                break;
            }

            var prefixMaxLen = maxLen - suffix.Length;
            var prefix = TruncateAndTrimDot(rawBase, prefixMaxLen);
            var candidate = prefix + suffix;
            if (!existsCheck(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to generate a collision-free sAMAccountName within length constraints.");
    }

    /// <summary>
    /// Formats a NetBIOS-compatible Computer Name as <c>{Section}-WKS-{Last4Serial}</c> (max 15 chars).
    /// </summary>
    public static string FormatComputerName(string section, string serialNumber, NamingRulesConfig? rules = null)
    {
        var cfg = rules ?? DefaultRules;
        var maxLen = cfg.MaxComputerNameLength > 0 ? cfg.MaxComputerNameLength : 15;
        var infix = string.IsNullOrEmpty(cfg.WorkstationInfix) ? "-WKS-" : cfg.WorkstationInfix.ToUpperInvariant();
        var suffixLen = cfg.SerialSuffixLength > 0 ? cfg.SerialSuffixLength : 4;

        var cleanSection = StripToAsciiAlphanumericUpper(section);
        if (string.IsNullOrEmpty(cleanSection))
        {
            throw new ArgumentException("Section prefix cannot be empty after sanitization.", nameof(section));
        }

        var cleanSerial = StripToAsciiAlphanumericUpper(serialNumber);
        if (cleanSerial.Length < suffixLen)
        {
            throw new ArgumentException($"Serial number must contain at least {suffixLen} alphanumeric characters.", nameof(serialNumber));
        }

        var maxSectionLen = maxLen - infix.Length - suffixLen;
        if (maxSectionLen < 1)
        {
            throw new InvalidOperationException("Naming rules leave no room for section prefix in computer name.");
        }

        if (cleanSection.Length > maxSectionLen)
        {
            cleanSection = cleanSection[..maxSectionLen];
        }

        var serialSuffix = cleanSerial[^suffixLen..];
        return $"{cleanSection}{infix}{serialSuffix}";
    }

    private static string FormatRank(string rank)
    {
        var trimmed = rank.Trim();
        var hasUpper = false;
        foreach (var ch in trimmed)
        {
            if (char.IsUpper(ch))
            {
                hasUpper = true;
                break;
            }
        }

        // Preserve deliberate casing like SSgt, LCpl, 1stLt, CIV; normalize all-lowercase inputs like "sgt" -> "Sgt"
        return hasUpper ? trimmed : NormalizeTitleCase(trimmed);
    }

    private static string TruncateAndTrimDot(string value, int maxLength)
    {
        var truncated = value.Length > maxLength ? value[..maxLength] : value;
        return truncated.TrimEnd('.');
    }

    private static string StripToAsciiAlphanumericLower(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString();
    }

    private static string StripToAsciiAlphanumericUpper(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToUpperInvariant(ch));
            }
        }

        return sb.ToString();
    }
}
