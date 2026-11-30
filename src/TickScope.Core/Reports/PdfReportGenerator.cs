using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TickScope.Core.Analysis;

namespace TickScope.Core.Reports;

public static class PdfReportGenerator
{
    private const string Accent = "#1F5E8C";

    static PdfReportGenerator() => QuestPDF.Settings.License = LicenseType.Community;

    public static void Generate(ReportData data, string path) => Build(data).GeneratePdf(path);

    public static byte[] Generate(ReportData data) => Build(data).GeneratePdf();

    private static Document Build(ReportData data)
    {
        var summary = ReportSummary.From(data.Positions);
        var positions = data.Positions.OrderBy(p => p.Position).ToList();

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(10));

            page.Header().PaddingBottom(10).Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text("Watch Timing Report").FontSize(20).Bold().FontColor(Accent);
                    c.Item().Text(string.IsNullOrWhiteSpace(data.WatchName) ? "Unnamed watch" : data.WatchName).FontSize(13);
                });
                row.ConstantItem(160).AlignRight().Text(data.Date.ToString("yyyy-MM-dd HH:mm")).FontColor(Colors.Grey.Darken1);
            });

            page.Content().Column(col =>
            {
                col.Spacing(14);

                col.Item().Element(Section("Watch")).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.ConstantColumn(110); c.RelativeColumn(); c.ConstantColumn(90); c.RelativeColumn(); });
                    string model = string.Join(" ", new[] { data.Brand, data.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (model.Length > 0 || !string.IsNullOrWhiteSpace(data.Reference))
                    {
                        KeyValue(t, "Model", Or(model, "–"));
                        KeyValue(t, "Reference", Or(data.Reference, "–"));
                    }
                    KeyValue(t, "Movement", Or(data.Movement, "Not specified"));
                    KeyValue(t, "Serial number", Or(data.SerialNumber, "–"));
                    bool fork = WatchMath.IsTuningFork(data.Bph);
                    KeyValue(t, "Beat rate", fork ? WatchMath.FormatBeatRate(data.Bph) : $"{data.Bph} bph ({data.Bph / 7200.0:0.##} Hz)");
                    KeyValue(t, "Lift angle", fork ? "n/a" : $"{data.LiftAngle:0.#}°");
                    if (!string.IsNullOrWhiteSpace(data.Owner)) { KeyValue(t, "Owner", data.Owner); KeyValue(t, "", ""); }
                });

                if (summary is null)
                {
                    col.Item().Text("No positions were recorded.").Italic();
                }
                else
                {
                    col.Item().Element(Section("Summary")).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                        Stat(t, "Mean rate", $"{summary.MeanRate:+0.0;-0.0;0.0} s/d");
                        Stat(t, "Positional delta", $"{summary.RateDelta:0.0} s/d");
                        Stat(t, "Max beat error", ReportSummary.FormatBeatError(summary.MaxBeatError));
                        Stat(t, "Mean amplitude", ReportSummary.FormatAmplitude(summary.MeanAmplitude, summary.MeanAmplitudeUncertain, summary.MeanAmplitudeOneSided));
                        Stat(t, "Horizontal amplitude", ReportSummary.FormatAmplitude(summary.HorizontalAmplitude, summary.HorizontalAmplitudeUncertain, summary.HorizontalAmplitudeOneSided));
                        Stat(t, "Vertical amplitude", ReportSummary.FormatAmplitude(summary.VerticalAmplitude, summary.VerticalAmplitudeUncertain, summary.VerticalAmplitudeOneSided));
                    });

                    col.Item().Element(Section("Positions")).Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn();
                            c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn();
                        });
                        t.Header(h =>
                        {
                            foreach (var title in new[] { "Position", "Rate (s/d)", "Amplitude", "Beat error", "Tick / tock amp.", "Beats", "Window" })
                                h.Cell().Background(Accent).Padding(4).Text(title).FontColor(Colors.White).Bold().FontSize(9);
                        });
                        int i = 0;
                        foreach (var p in positions)
                        {
                            var r = p.Result;
                            string bg = i++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
                            void Cell(string s) => t.Cell().Background(bg).Padding(4).Text(s);
                            Cell($"{p.Position.Label()} ({p.Position.Code()})");
                            Cell($"{r.RateSecPerDay:+0.0;-0.0;0.0}");
                            Cell(r.RateOnly ? "n/a" : Deg(r.Amplitude) + (double.IsNaN(r.Amplitude) ? "" : r.AmplitudeMark));
                            Cell(r.RateOnly ? "n/a" : $"{r.BeatErrorMs:0.0} ms");
                            Cell(r.RateOnly ? "n/a" : $"{Num(r.AmplitudeTick)} / {Num(r.AmplitudeTock)}");
                            Cell($"{r.BeatCount}");
                            Cell($"{r.WindowSeconds:0} s");
                        }
                    });
                    if (positions.Any(p => p.Result.CoAxial))
                        col.Item().Text("Co-axial escapement: its tick and tock sound unlike each other, so beat error and amplitude cannot be "
                                        + "read from the sound (that needs a timing machine with a co-axial program). Only the rate is measured.")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                    if (positions.Any(p => p.Result.TuningFork))
                        col.Item().Text("Tuning fork: the rate is measured from the frequency of its hum; it has no balance, so there is no beat error "
                                        + "or amplitude. Beats: timing points averaged (20 per second).")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                    if (positions.Any(p => !p.Result.RateOnly && !p.Result.AmplitudeConfident))
                        col.Item().Text($"* Amplitude uncertain: tick and tock disagree by more than {MeasurementResult.AmplitudeDisagreementLimit:0}°, "
                                        + $"or the reading is above about {MeasurementResult.MaxPlausibleAmplitude:0}°, more than a lever escapement can swing. "
                                        + "Treat it as a rough figure; averages marked * include such readings and are not assessed.")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                    if (positions.Any(p => !p.Result.RateOnly && p.Result.AmplitudeConfident && p.Result.AmplitudeOneSided))
                        col.Item().Text("† Amplitude from the tick or the tock only: the other's third sound could not be found (on some movements "
                                        + "one beat is a cluster of similar sounds). The balance swings equally far both ways, so the figure is sound, "
                                        + "but it could not be checked against the other side.")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);

                    col.Item().Element(Section("Assessment (rule of thumb)")).Column(c =>
                    {
                        c.Spacing(3);
                        foreach (var line in Assess(summary)) c.Item().Text("• " + line);
                        c.Item().PaddingTop(4).Text("Guidance values are common hobbyist rules of thumb for a fully wound watch. "
                            + "They are not a chronometer certification (ISO 3159 / COSC tests run over 15 days at several temperatures).")
                            .FontSize(8).FontColor(Colors.Grey.Darken1);
                    });
                }

                if (!string.IsNullOrWhiteSpace(data.Notes))
                    col.Item().Element(Section("Notes")).Text(data.Notes);

                var images = positions.Where(p => p.TraceImagePng is { Length: > 0 }).ToList();
                if (images.Count > 0)
                {
                    // Two charts per row; a row (captions with their charts) never splits across pages,
                    // and the heading only starts a page if there is room for the first row under it.
                    col.Item().Element(Section("Timing traces", minSpace: 200)).Column(c =>
                    {
                        c.Spacing(10);
                        foreach (var pair in images.Chunk(2))
                        {
                            c.Item().ShowEntire().Row(row =>
                            {
                                row.Spacing(14);
                                foreach (var p in pair)
                                {
                                    row.RelativeItem().Column(cell =>
                                    {
                                        cell.Item().Text(p.Position.Label()).Bold().FontSize(9);
                                        cell.Item().Image(p.TraceImagePng!).FitWidth();
                                    });
                                }
                                if (pair.Length == 1) row.RelativeItem();
                            });
                        }
                    });
                }

                if (data.History.Count > 0)
                {
                    col.Item().Element(Section("Measurement history", minSpace: 120)).Column(c =>
                    {
                        c.Spacing(6);
                        c.Item().Table(t =>
                        {
                            t.ColumnsDefinition(cd =>
                            {
                                cd.RelativeColumn(2); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn();
                                cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(3);
                            });
                            t.Header(h =>
                            {
                                foreach (var title in new[] { "Date", "Positions", "Mean rate", "Delta", "Amplitude", "Max BE", "Notes" })
                                    h.Cell().Background(Accent).Padding(4).Text(title).FontColor(Colors.White).Bold().FontSize(9);
                            });
                            var rows = data.History.Select(e => (e.Date, e.Summary, e.PositionCount, e.Notes, Current: false));
                            if (summary != null) rows = rows.Append((data.Date, summary, data.Positions.Count, "This report", Current: true));
                            int i = 0;
                            foreach (var (date, s, count, notes, current) in rows)
                            {
                                string bg = i++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
                                void Cell(string text)
                                {
                                    var span = t.Cell().Background(bg).Padding(4).Text(text).FontSize(9);
                                    if (current) span.Bold();
                                }
                                Cell(date.ToString("yyyy-MM-dd HH:mm"));
                                Cell($"{count}");
                                Cell($"{s.MeanRate:+0.0;-0.0;0.0} s/d");
                                Cell($"{s.RateDelta:0.0} s/d");
                                Cell(ReportSummary.FormatAmplitude(s.MeanAmplitude, s.MeanAmplitudeUncertain, s.MeanAmplitudeOneSided));
                                Cell(ReportSummary.FormatBeatError(s.MaxBeatError));
                                Cell(notes);
                            }
                        });
                        if (data.HistoryChartPng is { Length: > 0 }) c.Item().ShowEntire().Image(data.HistoryChartPng).FitWidth();
                    });
                }

            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span($"Generated by PMWT {AppInfo.DisplayVersion} · page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        }));
    }

    public static IEnumerable<string> Assess(ReportSummary s)
    {
        if (s.TuningFork)
        {
            yield return $"Mean rate {s.MeanRate:+0.0;-0.0;0.0} s/d: " + (Math.Abs(s.MeanRate) <= 2
                ? "within what tuning-fork watches were sold as (about a minute a month, ±2 s/d)."
                : Math.Abs(s.MeanRate) <= 5 ? "a little outside the original ±2 s/d; regulation could bring it in."
                : "well outside the original ±2 s/d; regulation or service recommended.");
            yield return $"Positional delta {s.RateDelta:0.0} s/d: " + (s.RateDelta <= 5 ? "good." : s.RateDelta <= 10 ? "fair." : "large.");
            yield break;
        }
        yield return $"Mean rate {s.MeanRate:+0.0;-0.0;0.0} s/d: " + (s.MeanRate is >= -4 and <= 6
            ? "within the COSC mean-rate band (−4 … +6 s/d)."
            : s.MeanRate is >= -10 and <= 15 ? "acceptable for a non-chronometer movement; regulation could improve it."
            : "outside typical tolerances; regulation recommended.");
        yield return $"Positional delta {s.RateDelta:0.0} s/d: " + (s.RateDelta <= 10 ? "good."
            : s.RateDelta <= 20 ? "fair." : "large; may indicate poise, hairspring or wear issues.");
        if (!double.IsNaN(s.MaxBeatError))
            yield return $"Beat error {s.MaxBeatError:0.0} ms: " + (s.MaxBeatError <= 0.5 ? "good."
                : s.MaxBeatError <= 1.0 ? "acceptable." : "high; the watch is out of beat.");
        // Amplitudes averaged from uncertain readings are not judged: "healthy" from tick 342° / tock 171° would mislead.
        if (!double.IsNaN(s.HorizontalAmplitude))
            yield return s.HorizontalAmplitudeUncertain
                ? $"Horizontal amplitude {s.HorizontalAmplitude:0}° *: not assessed, since tick and tock disagree (see the positions); the real figure could be well off."
                : $"Horizontal amplitude {s.HorizontalAmplitude:0}°{(s.HorizontalAmplitudeOneSided ? " †" : "")}: " + (s.HorizontalAmplitude >= 250 ? "healthy."
                  : s.HorizontalAmplitude >= 200 ? "fair; check the state of wind and lubrication." : "low; service may be needed.");
        if (!double.IsNaN(s.HorizontalAmplitude) && !double.IsNaN(s.VerticalAmplitude))
            yield return s.HorizontalAmplitudeUncertain || s.VerticalAmplitudeUncertain
                ? "Horizontal to vertical amplitude drop: not assessed, since some amplitudes are uncertain."
                : $"Horizontal to vertical amplitude drop {s.HorizontalAmplitude - s.VerticalAmplitude:0}°: "
                  + (s.HorizontalAmplitude - s.VerticalAmplitude <= 40 ? "normal." : "large; pivots or lubrication may need attention.");
    }

    /// <summary>Puts a heading above the container and returns the slot below it for the section body.</summary>
    /// <remarks>
    /// The heading moves to the next page unless at least <paramref name="minSpace"/> points are left,
    /// so a heading is never stranded at the bottom of a page without its content.
    /// </remarks>
    private static Func<IContainer, IContainer> Section(string title, float minSpace = 90) => container =>
    {
        IContainer body = null!;
        container.EnsureSpace(minSpace).Column(c =>
        {
            c.Item().PaddingBottom(4).BorderBottom(1).BorderColor(Accent).Text(title).FontSize(12).Bold().FontColor(Accent);
            body = c.Item().PaddingTop(4);
        });
        return body;
    };

    private static void KeyValue(TableDescriptor t, string key, string value)
    {
        t.Cell().PaddingVertical(2).Text(key).FontColor(Colors.Grey.Darken1);
        t.Cell().PaddingVertical(2).Text(value);
    }

    private static void Stat(TableDescriptor t, string label, string value) =>
        t.Cell().Padding(4).Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(Colors.Grey.Darken1);
            c.Item().Text(value).FontSize(14).Bold();
        });

    private static string Deg(double a) => double.IsNaN(a) ? "–" : $"{a:0}°";
    private static string Num(double a) => double.IsNaN(a) ? "–" : $"{a:0}";
    private static string Or(string s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s;
}
