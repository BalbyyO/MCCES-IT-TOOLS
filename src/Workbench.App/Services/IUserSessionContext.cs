using System.Diagnostics;
using System.Security.Principal;

namespace Workbench.App.Services;

/// <summary>
/// Represents the active Windows / RDP admin session identity and group membership checks.
/// </summary>
public interface IUserSessionContext
{
    string OperatorUpn { get; }
    string OperatorSam { get; }
    int RdpSessionId { get; }
    string MachineName { get; }
    bool IsMemberOfAnyGroup(IEnumerable<string> groupNames);
}

public sealed class WindowsUserSessionContext : IUserSessionContext
{
    public WindowsUserSessionContext()
    {
        OperatorSam = string.IsNullOrWhiteSpace(Environment.UserDomainName)
            ? Environment.UserName
            : $@"{Environment.UserDomainName}\{Environment.UserName}";
        OperatorUpn = $"{Environment.UserName}@mil";
        RdpSessionId = Process.GetCurrentProcess().SessionId;
        MachineName = Environment.MachineName;
    }

    public string OperatorUpn { get; }
    public string OperatorSam { get; }
    public int RdpSessionId { get; }
    public string MachineName { get; }

    public bool IsMemberOfAnyGroup(IEnumerable<string> groupNames)
    {
        ArgumentNullException.ThrowIfNull(groupNames);
        var targets = groupNames
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Select(g => g.Trim())
            .ToArray();

        if (targets.Length == 0)
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            foreach (var group in targets)
            {
                try
                {
                    if (principal.IsInRole(group))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Continue checking remaining configured groups
                }
            }

            if (identity.Groups is not null)
            {
                foreach (var sid in identity.Groups)
                {
                    try
                    {
                        var resolved = sid.Translate(typeof(NTAccount)).Value;
                        if (targets.Any(t => string.Equals(t, resolved, StringComparison.OrdinalIgnoreCase)
                                             || resolved.EndsWith($"\\{t}", StringComparison.OrdinalIgnoreCase)))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // Ignore unresolvable SIDs
                    }
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }
}
