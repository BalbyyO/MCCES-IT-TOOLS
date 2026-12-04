using Workbench.Core.Validation;
using Xunit;

namespace Workbench.Tests;

public sealed class IdentityFormatterTests
{
    [Theory]
    [InlineData("1234567890", PersonnelComponent.Active, "1234567890117274@mil")]
    [InlineData("1234567890", PersonnelComponent.Reserve, "1234567890117274@mil")]
    [InlineData("9876543210", PersonnelComponent.Civilian, "9876543210117272@mil")]
    public void FormatUpn_MapsAffiliationCodeByComponent(
        string edipi,
        PersonnelComponent component,
        string expectedUpn)
    {
        var actual = IdentityFormatter.FormatUpn(edipi, component);
        Assert.Equal(expectedUpn, actual);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("12345678901")]
    [InlineData("12345ABC90")]
    [InlineData("")]
    public void FormatUpn_RejectsInvalidEdipi(string invalidEdipi)
    {
        Assert.ThrowsAny<ArgumentException>(() => IdentityFormatter.FormatUpn(invalidEdipi, PersonnelComponent.Active));
    }

    [Theory]
    [InlineData("JOHN", "John")]
    [InlineData("  mary-jane  smith ", "Mary-Jane Smith")]
    [InlineData("O'CONNOR", "O'Connor")]
    [InlineData("de la cruz", "De La Cruz")]
    public void NormalizeTitleCase_HandlesAllCapsHyphensAndApostrophes(string input, string expected)
    {
        Assert.Equal(expected, IdentityFormatter.NormalizeTitleCase(input));
    }

    [Fact]
    public void FormatDisplayName_UsesLastRankFirstOrderAndPreservesMixedCaseRank()
    {
        Assert.Equal("Doe SSgt Jane", IdentityFormatter.FormatDisplayName("DOE", "SSgt", "JANE"));
        Assert.Equal("Smith Sgt John", IdentityFormatter.FormatDisplayName("SMITH", "sgt", "john"));
        Assert.Equal("Miller Jane", IdentityFormatter.FormatDisplayName("MILLER", null, "JANE"));
    }

    [Fact]
    public void FormatSamAccountName_StripsPunctuationEnforces20CharLimitAndCollisionSuffix()
    {
        var baseSam = IdentityFormatter.FormatSamAccountName("Mary-Jane", "O'Connor-Longsurname");
        Assert.Equal("maryjane.oconnorlong", baseSam);
        Assert.Equal(20, baseSam.Length);
        Assert.DoesNotContain("'", baseSam);
        Assert.DoesNotContain("-", baseSam);

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "maryjane.oconnorlong",
            "maryjane.oconnorlon1",
            "maryjane.oconnorlon2"
        };

        var nextSam = IdentityFormatter.FormatSamAccountName("Mary-Jane", "O'Connor-Longsurname", existing);
        Assert.Equal("maryjane.oconnorlon3", nextSam);
        Assert.True(nextSam.Length <= 20);
    }

    [Fact]
    public void FormatSamAccountName_DoubleDigitCollisionStillRespects20CharLimitAndTrimsTrailingDot()
    {
        // "christopher.anderson" is exact 20 chars; "christopher.anderso1" -> when prefix shrinks to 12 ("christopher.") trailing '.' trims to "christopher"
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "alexander12.smithson"
        };

        for (var i = 1; i <= 11; i++)
        {
            var next = IdentityFormatter.FormatSamAccountName("Alexander12", "Smithson", existing);
            Assert.True(next.Length <= 20, $"Candidate '{next}' exceeded 20 characters.");
            Assert.False(next.EndsWith('.'), $"Candidate '{next}' ended with a trailing dot.");
            existing.Add(next);
        }

        Assert.Contains("alexander12.smiths10", existing);
        Assert.Contains("alexander12.smiths11", existing);
    }

    [Theory]
    [InlineData("LAB101", "PF-001928-8F9A", "LAB101-WKS-8F9A")]
    [InlineData("CYBERLAB01", "5CD1234XYZ", "CYBERL-WKS-4XYZ")]
    [InlineData("it-02", "ab-1234", "IT02-WKS-1234")]
    public void FormatComputerName_ExtractsLast4SerialAndEnforces15CharLimit(
        string section,
        string serial,
        string expected)
    {
        var actual = IdentityFormatter.FormatComputerName(section, serial);
        Assert.Equal(expected, actual);
        Assert.True(actual.Length <= 15);
    }
}
