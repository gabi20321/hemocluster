using System.Globalization;
using HemoCluster.Application.Slides;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HemoCluster.Infrastructure.Slides;

/// <summary>The layout of the pdf report.</summary>
internal static class SlideReportDocument
{
    private const string Notice = "Research and demo use only — not for diagnosis";

    // same colors as the web page
    private const string Line = "#dbe2ea";
    private const string Quiet = "#52606f";
    private const string Error = "#a3261d";

    static SlideReportDocument()
    {
        // free for individuals and for companies below 1 million usd revenue
        QuestPDF.Settings.License = LicenseType.Community;
        // names can be in any alphabet, and a character without a font must not stop the whole report
        QuestPDF.Settings.UseSystemFonts = true;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

    public static byte[] Create(
        SlideState state, SlideSummaryResponse summary, SlideIntegrity integrity, DateTime createdAt)
    {
        // same numbers as in the web page, which orders fields by age and shows only the newest run of a field
        var fieldNumbers = state.Fields.Select((field, index) => (field.Id, Number: index + 1))
            .ToDictionary(field => field.Id, field => field.Number);
        var cells = state.Cells.GroupBy(cell => cell.FieldId)
            .SelectMany(field => field.GroupBy(cell => cell.CreatedAt).MaxBy(run => run.Key)!
                .OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ThenBy(cell => cell.Id)
                .Select((cell, index) => new NumberedCell(fieldNumbers[field.Key], index + 1, cell)))
            .OrderBy(cell => cell.Field).ThenBy(cell => cell.Number)
            .ToList();

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(text => text.FontSize(9));

            page.Header().PaddingBottom(14).BorderBottom(1).BorderColor(Line).PaddingBottom(6).Row(row =>
            {
                row.RelativeItem().Text("HemoCluster slide report").FontSize(14).Bold();
                row.AutoItem().AlignBottom().Text(Notice).Bold().FontColor(Error);
            });

            page.Content().Column(column =>
            {
                column.Spacing(16);
                column.Item().Element(item => Overview(item, state, cells, createdAt));
                column.Item().Element(item => SignOff(item, state, integrity));
                column.Item().Element(item => Differential(item, summary));
                column.Item().Element(item => RedCellSize(item, summary.RbcSize));
                column.Item().Element(item => Images(item, state));
                column.Item().Element(item => Reviews(item, state, cells));
            });

            page.Footer().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().Text(Notice).FontColor(Quiet);
                row.AutoItem().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontColor(Quiet));
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        })).WithMetadata(new DocumentMetadata
        {
            Title = $"HemoCluster report {state.Slide.ExternalSampleId}",
            Subject = Notice
        }).GeneratePdf();
    }

    private static void Overview(
        IContainer container, SlideState state, List<NumberedCell> cells, DateTime createdAt)
    {
        var models = cells.Select(cell => cell.Row.ModelVersion).Distinct().Order(StringComparer.Ordinal).ToList();
        Facts(container.Titled($"Slide {state.Slide.ExternalSampleId}"),
            ("Slide ID", state.Slide.Id.ToString()),
            ("Status", Words(state.Slide.Status)),
            ("Created", Time(state.Slide.CreatedAt)),
            ("Images", Count(state.Fields.Count)),
            ("Model versions", models.Count > 0 ? string.Join(", ", models) : "None, no cells were detected"),
            ("Report created", Time(createdAt)));
    }

    private static void SignOff(IContainer container, SlideState state, SlideIntegrity integrity)
    {
        container = container.Titled("Sign-off");
        if (integrity.Status == IntegrityStatus.NotSigned)
        {
            container.Text("Not signed off. The classes below can still change.");
            return;
        }

        container.Column(column =>
        {
            column.Spacing(4);
            if (state.Signature is { } signature)
            {
                Facts(column.Item(),
                    ("Signed off by", signature.SignedBy),
                    ("Signed off at", Time(signature.SignedAt)),
                    ("SHA-256", signature.StateSha256));
            }

            if (integrity.Status == IntegrityStatus.Valid)
            {
                column.Item().Text("Integrity check passed: nothing changed since the sign-off.");
            }
            else
            {
                column.Item().Text(text =>
                {
                    text.DefaultTextStyle(style => style.Bold().FontColor(Error));
                    text.Span(state.Signature is null
                        ? "WARNING: this slide is signed off, but its signature is missing."
                        : "WARNING: this slide no longer matches what was signed. Its data was changed after the sign-off.");
                });
                column.Item().Text($"SHA-256 now: {integrity.StateHash}");
            }
        });
    }

    private static void Differential(IContainer container, SlideSummaryResponse summary)
    {
        container = container.Titled("Cell counts");
        if (summary.TotalCells == 0)
        {
            container.Text("No cells counted on this slide.");
            return;
        }

        container.Column(column =>
        {
            Table(column.Item(),
                [("Class", 3), ("Cells", 1), ("% of all", 1), ("% of white", 1)],
                summary.Differential.Select(row => new[]
                {
                    ClassName(row.CellClass), Count(row.Count),
                    Number(row.PercentOfCells, "0.0"), Number(row.PercentOfWhiteCells, "0.0")
                }));
            column.Item().PaddingTop(4)
                .Text($"Counted in {Count(summary.TotalCells)} detected cells on this slide, not a full blood count.")
                .FontColor(Quiet);
        });
    }

    private static void RedCellSize(IContainer container, RbcSizeDispersion size) =>
        Table(container.Titled("Red cell size"),
            [
                ("Red cells", 1), ("Mean µm²", 1), ("SD µm²", 1), ("Variation (CV) %", 1.4f),
                ("25th percentile µm²", 1.6f), ("Median µm²", 1), ("75th percentile µm²", 1.6f)
            ],
            [[
                Count(size.Count), Number(size.MeanAreaUm2, "0.0"), Number(size.StdDevAreaUm2, "0.0"),
                Number(size.CoefficientOfVariationPercent, "0.0"), Number(size.P25AreaUm2, "0.0"),
                Number(size.MedianAreaUm2, "0.0"), Number(size.P75AreaUm2, "0.0")
            ]]);

    private static void Images(IContainer container, SlideState state)
    {
        // a field that was queued again has several jobs, and the newest one counts
        var results = state.Jobs.GroupBy(job => job.FieldId).ToDictionary(jobs => jobs.Key, jobs => jobs.Last().Status);
        Table(container.Titled("Images"),
            // the hash gets enough room for one line, so it can be copied and searched
            [("Field", 0.6f), ("Analysis", 1.4f), ("µm per pixel", 1.4f), ("SHA-256 of the image", 7.6f)],
            state.Fields.Select((field, index) => new[]
            {
                Count(index + 1),
                results.TryGetValue(field.Id, out var result) ? Words(result) : "None",
                Number(field.UmPerPixel, "0.######"),
                field.ContentSha256 ?? "Not recorded"
            }));
    }

    private static void Reviews(IContainer container, SlideState state, List<NumberedCell> cells)
    {
        container = container.Titled("Reviewed cells");
        var reviewed = cells.Where(cell => cell.Row.FinalClass is not null).ToList();
        if (reviewed.Count == 0)
        {
            container.Text("No cell was reviewed. Every class in this report is a prediction of the model.");
            return;
        }

        var changed = reviewed.Count(cell => cell.Row.FinalClass != cell.Row.PredictedClass);
        // an undo is a change too, so this names whoever is responsible for the class as it is now
        var lastChange = state.Audit.GroupBy(entry => entry.CellId)
            .ToDictionary(entries => entries.Key, entries => entries.MaxBy(entry => entry.CreatedAt)!);

        container.Column(column =>
        {
            column.Spacing(4);
            column.Item().Text(
                $"{Count(reviewed.Count)} of {Count(cells.Count)} cells were reviewed: "
                + $"{Count(changed)} changed and {Count(reviewed.Count - changed)} confirmed. "
                + "All other cells keep the class the model predicted.");
            Table(column.Item(),
                [("Cell", 2), ("Model prediction", 2.5f), ("Confidence", 1.5f), ("Reviewed class", 2.5f), ("Last change by", 2.7f), ("At", 3.1f)],
                reviewed.Select(cell =>
                {
                    var change = lastChange.GetValueOrDefault(cell.Row.Id);
                    return new[]
                    {
                        $"Field {cell.Field}, cell {cell.Number}",
                        ClassName(cell.Row.PredictedClass),
                        Number(cell.Row.Confidence * 100, "0") + "%",
                        ClassName(cell.Row.FinalClass!),
                        // names from before logins existed were typed by hand
                        change is null ? "Not recorded"
                            : change.ReviewerId is null ? $"{change.ReviewedBy} (not verified)" : change.ReviewedBy,
                        change is null ? "Not recorded" : Time(change.CreatedAt)
                    };
                }));
        });
    }

    private static IContainer Titled(this IContainer container, string title)
    {
        IContainer content = null!;
        // keeps a title together with the first lines below it
        container.EnsureSpace(60).Column(column =>
        {
            column.Item().PaddingBottom(4).Text(title).FontSize(11).Bold();
            content = column.Item();
        });
        return content;
    }

    private static void Facts(IContainer container, params (string Name, string Value)[] facts) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(90);
                columns.RelativeColumn();
            });
            foreach (var (name, value) in facts)
            {
                table.Cell().PaddingVertical(1).Text(name).FontColor(Quiet);
                table.Cell().PaddingVertical(1).Text(value);
            }
        });

    private static void Table(IContainer container, (string Title, float Width)[] columns, IEnumerable<string[]> rows) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var (_, width) in columns)
                {
                    definition.RelativeColumn(width);
                }
            });
            table.Header(header =>
            {
                foreach (var (title, _) in columns)
                {
                    header.Cell().BorderBottom(1).BorderColor(Line).PaddingVertical(3).PaddingRight(6)
                        .Text(title).FontColor(Quiet).SemiBold();
                }
            });
            foreach (var value in rows.SelectMany(row => row))
            {
                table.Cell().BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingRight(6).Text(value);
            }
        });

    private static string ClassName(string cellClass) => cellClass switch
    {
        "RBC" => "Red blood cell",
        // older model versions did not tell white cells apart
        "WBC" => "Untyped white cell",
        _ => Words(cellClass)
    };

    // SIGNED_OFF becomes Signed off
    private static string Words(string code) => code[0] + code[1..].Replace('_', ' ').ToLowerInvariant();

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double? value, string format) =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "n/a";

    private static string Time(DateTime value) =>
        value.ToUniversalTime().ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private sealed record NumberedCell(int Field, int Number, SlideState.CellRow Row);
}
