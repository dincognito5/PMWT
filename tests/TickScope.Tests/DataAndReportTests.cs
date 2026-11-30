using TickScope.Core.Analysis;
using TickScope.Core.Data;
using TickScope.Core.Reports;

namespace TickScope.Tests;

public class DataAndReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Repository_seeds_and_supports_crud()
    {
        var repo = new MovementRepository(new TickScopeDatabase(Path.Combine(_dir, "m.db")));
        var all = repo.GetAll();
        Assert.Contains(all, m => m.Caliber == "2824-2" && m.Bph == 28800 && m.BuiltIn);

        var custom = new Movement { Manufacturer = "Test", Caliber = "X1", Bph = 21600, LiftAngle = 49, Jewels = 17 };
        long id = repo.Save(custom);
        Assert.True(id > 0);

        custom.LiftAngle = 48;
        repo.Save(custom);
        Assert.Equal(48, repo.GetAll().Single(m => m.Id == id).LiftAngle);

        repo.Delete(id);
        Assert.DoesNotContain(repo.GetAll(), m => m.Id == id);

        var builtIn = repo.GetAll().First(m => m.BuiltIn);
        repo.Delete(builtIn.Id);
        repo.RestoreDefaults();
        Assert.Equal(all.Count, repo.GetAll().Count);
    }

    [Fact]
    public void Repository_rejects_invalid_movement()
    {
        var repo = new MovementRepository(new TickScopeDatabase(Path.Combine(_dir, "m.db")));
        Assert.Throws<ArgumentException>(() => repo.Save(new Movement { Caliber = "Bad", Bph = 100 }));
    }

    [Fact]
    public void Version_comes_from_build_props()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", TickScope.Core.AppInfo.Version);
        Assert.StartsWith(TickScope.Core.AppInfo.Version, TickScope.Core.AppInfo.DisplayVersion);
    }

    [Fact]
    public void Generates_pdf_report()
    {
        var data = new ReportData
        {
            WatchName = "Test watch", Movement = "ETA 2824-2", Bph = 28800, LiftAngle = 51, Notes = "Serviced 2025.",
            Positions =
            [
                new(WatchPosition.DialUp, new MeasurementResult(28800, 3.2, 0.3, 285, 284, 286, 80, 10), DateTime.Now, null),
                new(WatchPosition.CrownDown, new MeasurementResult(28800, -1.5, 0.4, 250, 251, 249, 80, 10), DateTime.Now, null),
            ],
        };
        var pdf = PdfReportGenerator.Generate(data);
        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));

        var s = ReportSummary.From(data.Positions)!;
        Assert.Equal(4.7, s.RateDelta, 6);
        Assert.Equal(285, s.HorizontalAmplitude);
        Assert.Equal(250, s.VerticalAmplitude);
    }
}
