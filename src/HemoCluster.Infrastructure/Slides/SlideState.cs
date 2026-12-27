using System.Buffers;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;

namespace HemoCluster.Infrastructure.Slides;

/// <summary>Everything a signature covers. Embeddings are left out, because no result shown to a user contains them.</summary>
internal sealed record SlideState(
    SlideState.SlideRow Slide,
    IReadOnlyList<SlideState.FieldRow> Fields,
    IReadOnlyList<SlideState.JobRow> Jobs,
    IReadOnlyList<SlideState.CellRow> Cells,
    IReadOnlyList<SlideState.AuditRow> Audit,
    SlideState.SignatureRow? Signature)
{
    // existing signatures depend on every name, value and position written below,
    // so any change needs a new version and the old way kept for slides signed with it
    public const int FormatVersion = 1;

    // uuids sort the same way everywhere, unlike text
    private const string LoadSql = """
        SELECT id AS Id, external_sample_id AS ExternalSampleId, status AS Status, created_at AS CreatedAt
        FROM slides WHERE id = @slideId;

        SELECT id AS Id, content_sha256 AS ContentSha256, um_per_pixel AS UmPerPixel, quality_score AS QualityScore
        FROM microscope_fields WHERE slide_id = @slideId ORDER BY id;

        SELECT j.id AS Id, j.field_id AS FieldId, j.status AS Status
        FROM processing_jobs j JOIN microscope_fields f ON f.id = j.field_id
        WHERE f.slide_id = @slideId ORDER BY j.id;

        SELECT c.id AS Id, c.field_id AS FieldId,
               c.bbox_x AS X, c.bbox_y AS Y, c.bbox_w AS Width, c.bbox_h AS Height,
               c.area_um2 AS AreaUm2, c.circularity AS Circularity, c.nc_ratio AS NcRatio,
               c.model_version AS ModelVersion, c.predicted_class AS PredictedClass, c.confidence AS Confidence,
               c.final_class AS FinalClass, c.created_at AS CreatedAt
        FROM detected_cells c JOIN microscope_fields f ON f.id = c.field_id
        WHERE f.slide_id = @slideId ORDER BY c.id;

        SELECT a.id AS Id, a.batch_id AS BatchId, a.cell_id AS CellId, a.previous_class AS PreviousClass,
               a.new_class AS NewClass, a.reviewed_by AS ReviewedBy, a.reviewer_id AS ReviewerId,
               a.created_at AS CreatedAt, a.reverts_batch_id AS RevertsBatchId
        FROM hitl_audit_logs a
        JOIN detected_cells c ON c.id = a.cell_id
        JOIN microscope_fields f ON f.id = c.field_id
        WHERE f.slide_id = @slideId ORDER BY a.id;

        SELECT state_sha256 AS StateSha256, signed_by_id AS SignedById, signed_by AS SignedBy, signed_at AS SignedAt
        FROM slide_sign_offs WHERE slide_id = @slideId;
        """;

    /// <summary>The transaction must see one consistent state: a snapshot, or a lock on the slide.</summary>
    public static async Task<SlideState?> LoadAsync(
        DbTransaction transaction, Guid slideId, CancellationToken cancellationToken)
    {
        await using var rows = await transaction.Connection!.QueryMultipleAsync(
            new CommandDefinition(LoadSql, new { slideId }, transaction, cancellationToken: cancellationToken));

        return await rows.ReadSingleOrDefaultAsync<SlideRow>() is { } slide
            ? new SlideState(
                slide,
                (await rows.ReadAsync<FieldRow>()).AsList(),
                (await rows.ReadAsync<JobRow>()).AsList(),
                (await rows.ReadAsync<CellRow>()).AsList(),
                (await rows.ReadAsync<AuditRow>()).AsList(),
                await rows.ReadSingleOrDefaultAsync<SignatureRow>())
            : null;
    }

    public string ComputeHash()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            Write(json);
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    private void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteNumber("format", FormatVersion);

        json.WriteStartObject("slide");
        json.WriteString("id", Slide.Id);
        json.WriteString("externalSampleId", Slide.ExternalSampleId);
        json.WriteString("status", Slide.Status);
        json.WriteString("createdAt", Timestamp(Slide.CreatedAt));
        json.WriteEndObject();

        json.WriteStartArray("fields");
        foreach (var field in Fields)
        {
            json.WriteStartObject();
            json.WriteString("id", field.Id);
            json.WriteString("contentSha256", field.ContentSha256);
            json.WriteNumber("umPerPixel", field.UmPerPixel);
            WriteNumberOrNull(json, "qualityScore", field.QualityScore);
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("jobs");
        foreach (var job in Jobs)
        {
            json.WriteStartObject();
            json.WriteString("id", job.Id);
            json.WriteString("fieldId", job.FieldId);
            json.WriteString("status", job.Status);
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("cells");
        foreach (var cell in Cells)
        {
            json.WriteStartObject();
            json.WriteString("id", cell.Id);
            json.WriteString("fieldId", cell.FieldId);
            json.WriteNumber("x", cell.X);
            json.WriteNumber("y", cell.Y);
            json.WriteNumber("width", cell.Width);
            json.WriteNumber("height", cell.Height);
            json.WriteNumber("areaUm2", cell.AreaUm2);
            json.WriteNumber("circularity", cell.Circularity);
            json.WriteNumber("ncRatio", cell.NcRatio);
            json.WriteString("modelVersion", cell.ModelVersion);
            json.WriteString("predictedClass", cell.PredictedClass);
            json.WriteNumber("confidence", cell.Confidence);
            // null tells an unreviewed prediction from a confirmed one
            json.WriteString("finalClass", cell.FinalClass);
            json.WriteString("effectiveClass", cell.FinalClass ?? cell.PredictedClass);
            json.WriteString("createdAt", Timestamp(cell.CreatedAt));
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("audit");
        foreach (var entry in Audit)
        {
            json.WriteStartObject();
            json.WriteString("id", entry.Id);
            json.WriteString("batchId", entry.BatchId);
            json.WriteString("cellId", entry.CellId);
            json.WriteString("previousClass", entry.PreviousClass);
            json.WriteString("newClass", entry.NewClass);
            json.WriteString("reviewedBy", entry.ReviewedBy);
            json.WriteString("reviewerId", entry.ReviewerId?.ToString());
            json.WriteString("createdAt", Timestamp(entry.CreatedAt));
            json.WriteString("revertsBatchId", entry.RevertsBatchId?.ToString());
            json.WriteEndObject();
        }
        json.WriteEndArray();

        // the hash itself cannot be part of what it covers
        if (Signature is null)
        {
            json.WriteNull("signature");
        }
        else
        {
            json.WriteStartObject("signature");
            json.WriteString("signedById", Signature.SignedById);
            json.WriteString("signedBy", Signature.SignedBy);
            json.WriteString("signedAt", Timestamp(Signature.SignedAt));
            json.WriteEndObject();
        }

        json.WriteEndObject();
    }

    private static void WriteNumberOrNull(Utf8JsonWriter json, string name, double? value)
    {
        if (value is null)
        {
            json.WriteNull(name);
        }
        else
        {
            json.WriteNumber(name, value.Value);
        }
    }

    // microseconds, the precision postgres stores
    private static string Timestamp(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    internal sealed record SlideRow(Guid Id, string ExternalSampleId, string Status, DateTime CreatedAt);

    internal sealed record FieldRow(Guid Id, string? ContentSha256, double UmPerPixel, double? QualityScore);

    internal sealed record JobRow(Guid Id, Guid FieldId, string Status);

    internal sealed record CellRow(
        Guid Id, Guid FieldId, int X, int Y, int Width, int Height,
        double AreaUm2, double Circularity, double NcRatio,
        string ModelVersion, string PredictedClass, double Confidence, string? FinalClass, DateTime CreatedAt);

    internal sealed record AuditRow(
        Guid Id, Guid BatchId, Guid CellId, string PreviousClass, string NewClass,
        string ReviewedBy, Guid? ReviewerId, DateTime CreatedAt, Guid? RevertsBatchId);

    internal sealed record SignatureRow(string StateSha256, Guid SignedById, string SignedBy, DateTime SignedAt);
}
