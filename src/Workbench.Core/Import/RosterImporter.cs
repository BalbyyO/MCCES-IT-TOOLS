using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Workbench.Core.Validation;

namespace Workbench.Core.Import;

/// <summary>
/// Offline roster importer supporting <c>.xlsx</c> (via ClosedXML) and <c>.csv</c> files
/// with strict allowlist input sanitization and row-level diagnostics.
/// </summary>
public sealed partial class RosterImporter
{
    public const long MaxImportFileBytes = 10 * 1024 * 1024;
    public const int MaxImportRows = 5000;

    [GeneratedRegex(@"^\d{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex EdipiAllowlistRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{2,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex EmployeeIdAllowlistRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z\s'\-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex PersonNameAllowlistRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\s/\-]{0,19}$", RegexOptions.CultureInvariant)]
    private static partial Regex RankAllowlistRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex CourseCodeAllowlistRegex();

    public RosterImportResult ImportFile(string filePath, string? upnFormatMode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Roster file not found.", filePath);
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ImportXlsx(filePath, upnFormatMode),
            ".csv" => ImportCsv(filePath, upnFormatMode),
            _ => throw new NotSupportedException($"Unsupported roster file extension '{ext}'. Expected '.xlsx' or '.csv'.")
        };
    }

    public RosterImportResult ImportXlsx(string filePath, string? upnFormatMode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ValidateInputFileSafety(filePath);
        using var workbook = new XLWorkbook(filePath);
        var worksheet = workbook.Worksheets.FirstOrDefault();
        if (worksheet is null)
        {
            return new RosterImportResult(
                [],
                [new RosterValidationDiagnostic(0, "*", RosterDiagnosticSeverity.Error, "EMPTY_WORKBOOK", "Workbook contains no worksheets.")],
                0);
        }

        var usedRange = worksheet.RangeUsed();
        if (usedRange is null)
        {
            return new RosterImportResult(
                [],
                [new RosterValidationDiagnostic(0, "*", RosterDiagnosticSeverity.Error, "EMPTY_WORKSHEET", "Worksheet contains no data rows.")],
                0);
        }

        var rows = new List<(int RowNumber, List<string> Cells)>();
        var firstCol = usedRange.FirstColumn().ColumnNumber();
        var lastCol = usedRange.LastColumn().ColumnNumber();
        var firstRow = usedRange.FirstRow().RowNumber();
        var lastRow = usedRange.LastRow().RowNumber();
        if (lastRow - firstRow > MaxImportRows)
        {
            throw new InvalidDataException($"Roster exceeds maximum supported row limit ({MaxImportRows}).");
        }

        for (var r = firstRow; r <= lastRow; r++)
        {
            var cells = new List<string>(lastCol - firstCol + 1);
            for (var c = firstCol; c <= lastCol; c++)
            {
                cells.Add(worksheet.Cell(r, c).GetFormattedString().Trim());
            }

            rows.Add((r, cells));
        }

        return ParseRows(rows, upnFormatMode);
    }

    public RosterImportResult ImportCsv(string filePath, string? upnFormatMode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ValidateInputFileSafety(filePath);
        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var content = reader.ReadToEnd();
        return ImportCsvContent(content, upnFormatMode);
    }

    public RosterImportResult ImportCsvContent(string csvContent, string? upnFormatMode = null)
    {
        ArgumentNullException.ThrowIfNull(csvContent);

        var rawRecords = ParseRfc4180Csv(csvContent);
        var rows = rawRecords
            .Select((cells, idx) => (RowNumber: idx + 1, Cells: cells))
            .ToList();

        return ParseRows(rows, upnFormatMode);
    }

    private static RosterImportResult ParseRows(IReadOnlyList<(int RowNumber, List<string> Cells)> rows, string? upnFormatMode = null)
    {
        var diagnostics = new List<RosterValidationDiagnostic>();
        var validRows = new List<RosterEntry>();

        if (rows.Count == 0)
        {
            diagnostics.Add(new RosterValidationDiagnostic(0, "*", RosterDiagnosticSeverity.Error, "MISSING_HEADER", "Roster file is empty."));
            return new RosterImportResult(validRows, diagnostics, 0);
        }

        if (rows.Count - 1 > MaxImportRows)
        {
            throw new InvalidDataException($"Roster exceeds maximum supported row limit ({MaxImportRows}).");
        }

        var headerRow = rows[0];
        var columnMap = MapHeaders(headerRow.Cells);

        var requiredColumns = new[] { "EDIPI", "FirstName", "LastName", "Component" };
        var missingRequired = requiredColumns.Where(col => !columnMap.ContainsKey(col)).ToList();
        if (missingRequired.Count > 0)
        {
            foreach (var missing in missingRequired)
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    headerRow.RowNumber,
                    missing,
                    RosterDiagnosticSeverity.Error,
                    "MISSING_COLUMN",
                    $"Required header column '{missing}' was not found."));
            }

            return new RosterImportResult(validRows, diagnostics, 0);
        }

        var seenEdipis = new HashSet<string>(StringComparer.Ordinal);
        var dataRowsProcessed = 0;

        for (var i = 1; i < rows.Count; i++)
        {
            var (rowNumber, cells) = rows[i];
            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            dataRowsProcessed++;
            var rowHasError = false;

            string GetCell(string canonicalColumn)
                => columnMap.TryGetValue(canonicalColumn, out var index) && index < cells.Count
                    ? cells[index].Trim()
                    : string.Empty;

            var edipi = GetCell("EDIPI");
            var firstName = GetCell("FirstName");
            var lastName = GetCell("LastName");
            var rank = GetCell("Rank");
            var componentRaw = GetCell("Component");
            var courseCode = GetCell("CourseCode");

            foreach (var (colName, rawVal) in new[]
            {
                ("EDIPI", edipi),
                ("FirstName", firstName),
                ("LastName", lastName),
                ("Rank", rank),
                ("Component", componentRaw),
                ("CourseCode", courseCode)
            })
            {
                if (HasFormulaInjectionPrefix(rawVal))
                {
                    diagnostics.Add(new RosterValidationDiagnostic(
                        rowNumber,
                        colName,
                        RosterDiagnosticSeverity.Error,
                        "FORMULA_INJECTION_BLOCKED",
                        "Cell begins with a potentially unsafe spreadsheet formula character (=, +, -, @).",
                        rawVal));
                    rowHasError = true;
                }
            }

            var isEnterpriseIdMode = string.Equals(upnFormatMode, "EnterpriseEmployeeId", StringComparison.OrdinalIgnoreCase);
            var idValid = isEnterpriseIdMode
                ? EmployeeIdAllowlistRegex().IsMatch(edipi)
                : EdipiAllowlistRegex().IsMatch(edipi);
            if (!idValid)
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "EDIPI",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_EDIPI",
                    isEnterpriseIdMode
                        ? "EmployeeID must be 3-32 alphanumeric characters (., _, - allowed)."
                        : "EDIPI must be exactly 10 numeric digits.",
                    edipi));
                rowHasError = true;
            }
            else if (!seenEdipis.Add(edipi))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "EDIPI",
                    RosterDiagnosticSeverity.Error,
                    "DUPLICATE_EDIPI",
                    $"Duplicate EDIPI '{edipi}' encountered in roster.",
                    edipi));
                rowHasError = true;
            }

            if (!TryParseComponent(componentRaw, out var component))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "Component",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_COMPONENT",
                    "Component must be one of: Active, Reserve, Civilian.",
                    componentRaw));
                rowHasError = true;
            }

            if (!IsSafeName(firstName))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "FirstName",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_FIRST_NAME",
                    "FirstName contains disallowed characters or is empty.",
                    firstName));
                rowHasError = true;
            }

            if (!IsSafeName(lastName))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "LastName",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_LAST_NAME",
                    "LastName contains disallowed characters or is empty.",
                    lastName));
                rowHasError = true;
            }

            if (!string.IsNullOrEmpty(rank) && !RankAllowlistRegex().IsMatch(rank))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "Rank",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_RANK",
                    "Rank contains disallowed characters.",
                    rank));
                rowHasError = true;
            }

            if (!string.IsNullOrEmpty(courseCode) && !CourseCodeAllowlistRegex().IsMatch(courseCode))
            {
                diagnostics.Add(new RosterValidationDiagnostic(
                    rowNumber,
                    "CourseCode",
                    RosterDiagnosticSeverity.Error,
                    "INVALID_COURSE_CODE",
                    "CourseCode contains disallowed characters.",
                    courseCode));
                rowHasError = true;
            }

            if (!rowHasError)
            {
                validRows.Add(new RosterEntry
                {
                    RowNumber = rowNumber,
                    Edipi = edipi,
                    FirstName = IdentityFormatter.NormalizeTitleCase(firstName),
                    LastName = IdentityFormatter.NormalizeTitleCase(lastName),
                    Rank = rank,
                    Component = component,
                    CourseCode = string.IsNullOrEmpty(courseCode) ? null : courseCode.ToUpperInvariant()
                });
            }
        }

        return new RosterImportResult(validRows, diagnostics, dataRowsProcessed);
    }

    private static bool IsSafeName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return PersonNameAllowlistRegex().IsMatch(value);
    }

    private static bool TryParseComponent(string raw, out PersonnelComponent component)
    {
        switch (raw.Trim().ToUpperInvariant())
        {
            case "ACTIVE":
            case "ACTIVE DUTY":
                component = PersonnelComponent.Active;
                return true;
            case "RESERVE":
            case "RESERVES":
                component = PersonnelComponent.Reserve;
                return true;
            case "CIVILIAN":
            case "CIV":
                component = PersonnelComponent.Civilian;
                return true;
            default:
                component = default;
                return false;
        }
    }

    private static Dictionary<string, int> MapHeaders(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Count; i++)
        {
            var normalized = NormalizeHeader(headers[i]);
            var canonical = normalized switch
            {
                "edipi" or "dodid" or "dodnumber" or "employeeid" or "empid" or "userid" => "EDIPI",
                "firstname" or "first" or "givenname" => "FirstName",
                "lastname" or "last" or "surname" => "LastName",
                "rank" or "grade" or "paygrade" => "Rank",
                "component" or "affiliation" or "personnelcomponent" => "Component",
                "course" or "coursecode" => "CourseCode",
                _ => null
            };

            if (canonical is not null && !map.ContainsKey(canonical))
            {
                map[canonical] = i;
            }
        }

        return map;
    }

    private static string NormalizeHeader(string header)
    {
        var sb = new StringBuilder(header.Length);
        foreach (var ch in header)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString();
    }

    private static List<List<string>> ParseRfc4180Csv(string content)
    {
        var records = new List<List<string>>();
        var currentRow = new List<string>();
        var currentField = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(ch);
                }

                continue;
            }

            if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == ',')
            {
                currentRow.Add(currentField.ToString().Trim());
                currentField.Clear();
            }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                {
                    i++;
                }

                currentRow.Add(currentField.ToString().Trim());
                currentField.Clear();
                records.Add(currentRow);
                currentRow = [];
            }
            else
            {
                currentField.Append(ch);
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString().Trim());
            records.Add(currentRow);
        }

        return records;
    }

    public static void ValidateInputFileSafety(string filePath, long maxBytes = MaxImportFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Import file not found.", filePath);
        }

        var attrs = File.GetAttributes(filePath);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException($"Import file '{Path.GetFileName(filePath)}' is a symbolic link/reparse point, which is prohibited.");
        }

        var info = new FileInfo(filePath);
        if (info.Length > maxBytes)
        {
            throw new InvalidDataException($"Import file '{info.Name}' ({info.Length:N0} bytes) exceeds the {maxBytes:N0}-byte security limit.");
        }
    }

    public static bool HasFormulaInjectionPrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var first = value.TrimStart()[0];
        return first is '=' or '+' or '-' or '@';
    }
}
