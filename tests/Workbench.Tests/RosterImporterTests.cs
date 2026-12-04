using ClosedXML.Excel;
using Workbench.Core.Import;
using Workbench.Core.Validation;
using Xunit;

namespace Workbench.Tests;

public sealed class RosterImporterTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RosterImporter _importer = new();

    public RosterImporterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-roster-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void ImportCsv_ParsesValidRowsAndFlagsInvalidEdipiComponentAndInjection()
    {
        var csvPath = Path.Combine(_tempDir, "roster.csv");
        var csv = string.Join(Environment.NewLine,
        [
            "DoD ID,First Name,Last Name,Rank,Affiliation,CourseCode",
            "1234567890,JANE,DOE,SSgt,Active,CRSA",
            "0987654321,\"O'CONNOR\",SMITH,CIV,Civilian,CRSA",
            "12345,Bad,Edipi,Sgt,Reserve,CRSA",
            "1111111111,Bad,Component,Cpl,Contractor,CRSA",
            "2222222222,=CMD|calc,Formula,Sgt,Active,CRSA",
            "1234567890,Duplicate,Edipi,Sgt,Active,CRSA"
        ]);
        File.WriteAllText(csvPath, csv);

        var result = _importer.ImportFile(csvPath);

        Assert.True(result.HasErrors);
        Assert.Equal(6, result.TotalRowsProcessed);
        Assert.Equal(2, result.ValidRows.Count);

        Assert.Equal("1234567890", result.ValidRows[0].Edipi);
        Assert.Equal("Jane", result.ValidRows[0].FirstName);
        Assert.Equal("Doe", result.ValidRows[0].LastName);
        Assert.Equal(PersonnelComponent.Active, result.ValidRows[0].Component);

        Assert.Equal("0987654321", result.ValidRows[1].Edipi);
        Assert.Equal("O'Connor", result.ValidRows[1].FirstName);
        Assert.Equal(PersonnelComponent.Civilian, result.ValidRows[1].Component);

        Assert.Contains(result.Diagnostics, d => d.Code == "INVALID_EDIPI" && d.RowNumber == 4);
        Assert.Contains(result.Diagnostics, d => d.Code == "INVALID_COMPONENT" && d.RowNumber == 5);
        Assert.Contains(result.Diagnostics, d => d.Code == "INVALID_FIRST_NAME" && d.RowNumber == 6);
        Assert.Contains(result.Diagnostics, d => d.Code == "DUPLICATE_EDIPI" && d.RowNumber == 7);
    }

    [Fact]
    public void ImportXlsx_ReadsClosedXmlFixtureAndFlagsInvalidRows()
    {
        var xlsxPath = Path.Combine(_tempDir, "roster.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var ws = workbook.Worksheets.Add("Roster");
            ws.Cell(1, 1).Value = "EDIPI";
            ws.Cell(1, 2).Value = "FirstName";
            ws.Cell(1, 3).Value = "LastName";
            ws.Cell(1, 4).Value = "Rank";
            ws.Cell(1, 5).Value = "Component";
            ws.Cell(1, 6).Value = "Course";

            ws.Cell(2, 1).Value = "5556667778";
            ws.Cell(2, 2).Value = "ALEX";
            ws.Cell(2, 3).Value = "RIVERA";
            ws.Cell(2, 4).Value = "LCpl";
            ws.Cell(2, 5).Value = "Reserve";
            ws.Cell(2, 6).Value = "CRSA";

            ws.Cell(3, 1).Value = "INVALID123";
            ws.Cell(3, 2).Value = "Bad";
            ws.Cell(3, 3).Value = "Row";
            ws.Cell(3, 4).Value = "Sgt";
            ws.Cell(3, 5).Value = "UnknownComp";
            ws.Cell(3, 6).Value = "CRSA";

            workbook.SaveAs(xlsxPath);
        }

        var result = _importer.ImportFile(xlsxPath);

        Assert.True(result.HasErrors);
        Assert.Equal(2, result.TotalRowsProcessed);
        Assert.Single(result.ValidRows);
        Assert.Equal("5556667778", result.ValidRows[0].Edipi);
        Assert.Equal("Alex", result.ValidRows[0].FirstName);
        Assert.Equal("Rivera", result.ValidRows[0].LastName);
        Assert.Equal(PersonnelComponent.Reserve, result.ValidRows[0].Component);

        Assert.Contains(result.Diagnostics, d => d.Code == "INVALID_EDIPI" && d.RowNumber == 3);
        Assert.Contains(result.Diagnostics, d => d.Code == "INVALID_COMPONENT" && d.RowNumber == 3);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
