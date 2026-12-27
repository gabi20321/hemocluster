using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HemoCluster.Application.Storage;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace HemoCluster.IntegrationTests;

public sealed class ReviewTests(ApiFixture fixture)
{
    [Fact]
    public async Task The_same_upload_is_stored_and_queued_only_once()
    {
        var reviewer = await fixture.LoginAsync("Reviewer");
        var (sampleId, image) = ($"test-{Guid.NewGuid():N}", ApiFixture.TestImage());

        var together = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => reviewer.UploadAsync(sampleId, image)));
        Assert.Single(together, answer => answer.StatusCode == HttpStatusCode.Accepted);
        Assert.Equal(4, together.Count(answer => answer.StatusCode == HttpStatusCode.OK));
        var first = await Task.FromResult(together.First(answer => answer.StatusCode == HttpStatusCode.Accepted))
            .ReadAsync(HttpStatusCode.Accepted);

        var again = await reviewer.UploadAsync(sampleId, image).ReadAsync(HttpStatusCode.OK);

        Assert.True(again.GetProperty("alreadyUploaded").GetBoolean());
        Assert.Equal(first.GetProperty("jobId").GetGuid(), again.GetProperty("jobId").GetGuid());
        await using var connection = fixture.Database.CreateConnection();
        Assert.Equal((1, 1), await connection.QuerySingleAsync<(int, int)>(
            """
            SELECT count(DISTINCT f.id)::int, count(j.id)::int
            FROM slides s JOIN microscope_fields f ON f.slide_id = s.id JOIN processing_jobs j ON j.field_id = f.id
            WHERE s.external_sample_id = @sampleId
            """, new { sampleId }));
    }

    [Fact]
    public async Task Uploading_again_brings_a_deleted_image_back()
    {
        var reviewer = await fixture.LoginAsync("Reviewer");
        var (sampleId, image) = ($"test-{Guid.NewGuid():N}", ApiFixture.TestImage());
        var field = (await reviewer.UploadAsync(sampleId, image).ReadAsync(HttpStatusCode.Accepted))
            .GetProperty("fieldId").GetGuid();
        await using var connection = fixture.Database.CreateConnection();
        var key = await connection.QuerySingleAsync<string>(
            "SELECT storage_key FROM microscope_fields WHERE id = @field", new { field });
        await fixture.Services.GetRequiredService<IImageStorage>().DeleteAsync(key, TestContext.Current.CancellationToken);
        await reviewer.GetAsync($"/api/v1/fields/{field}/image").ReadAsync(HttpStatusCode.NotFound);

        await reviewer.UploadAsync(sampleId, image).ReadAsync(HttpStatusCode.OK);

        Assert.Equal(image, await reviewer.GetByteArrayAsync($"/api/v1/fields/{field}/image"));
    }

    [Fact]
    public async Task Undo_restores_the_cells_and_only_adds_to_the_audit_trail()
    {
        var reviewer = await fixture.LoginAsync("Reviewer");
        var slide = await fixture.CreateAnalysedSlideAsync(reviewer);
        var batch = await reviewer.PostAsJsonAsync("/api/v1/cells/batch-reclassify",
            new { cells = await reviewer.CellVersionsAsync(slide), newClass = "PLATELET" }).ReadAsync(HttpStatusCode.OK);
        var before = await AuditTrailAsync(slide);
        Assert.Equal(slide.CellIds.Length, before.Count);
        Assert.Equal(["PLATELET"], (await FinalClassesAsync(slide)).Distinct());

        var undo = $"/api/v1/cells/batch-reclassify/{batch.GetProperty("batchId").GetGuid()}/undo";
        var cells = batch.GetProperty("cells");
        await reviewer.PostAsJsonAsync(undo, new { cells }).ReadAsync(HttpStatusCode.OK);

        var after = await AuditTrailAsync(slide);
        Assert.Equal(before, after.Take(before.Count));
        Assert.Equal(before.Count * 2, after.Count);
        Assert.Equal([null], (await FinalClassesAsync(slide)).Distinct());

        // a second undo has nothing left to restore and writes nothing
        await reviewer.PostAsJsonAsync(undo, new { cells }).AssertConflictAsync("STALE_CELLS");
        Assert.Equal(after, await AuditTrailAsync(slide));
    }

    [Fact]
    public async Task A_signed_slide_is_locked_and_later_tampering_is_found()
    {
        var admin = await fixture.LoginAsync("Admin");
        var slide = await fixture.CreateAnalysedSlideAsync(admin);
        var batch = await admin.PostAsJsonAsync("/api/v1/cells/batch-reclassify",
            new { cells = await admin.CellVersionsAsync(slide), newClass = "NEUTROPHIL" }).ReadAsync(HttpStatusCode.OK);
        var integrity = $"/api/v1/slides/{slide.Id}/integrity";
        var signOff = $"/api/v1/slides/{slide.Id}/sign-off";
        var seen = await admin.GetAsync(integrity).ReadAsync(HttpStatusCode.OK);
        var stateHash = seen.GetProperty("stateHash").GetString();
        Assert.Equal(stateHash, (await admin.GetAsync(integrity).ReadAsync(HttpStatusCode.OK)).GetProperty("stateHash").GetString());

        await admin.PostAsJsonAsync(signOff, new { stateHash = new string('0', 64) }).AssertConflictAsync("SLIDE_CHANGED");
        var signed = await admin.PostAsJsonAsync(signOff, new { stateHash }).ReadAsync(HttpStatusCode.OK);

        var hash = signed.GetProperty("signedHash").GetString();
        Assert.Matches("^[0-9a-f]{64}$", hash);
        var check = await admin.GetAsync(integrity).ReadAsync(HttpStatusCode.OK);
        Assert.Equal(("VALID", hash, hash), (check.GetProperty("status").GetString(),
            check.GetProperty("signedHash").GetString(), check.GetProperty("stateHash").GetString()));

        var trail = await AuditTrailAsync(slide);
        await admin.PostAsJsonAsync("/api/v1/cells/batch-reclassify",
            new { cells = await admin.CellVersionsAsync(slide), newClass = "RBC" }).AssertConflictAsync("SLIDE_SIGNED_OFF");
        await admin.PostAsJsonAsync($"/api/v1/cells/batch-reclassify/{batch.GetProperty("batchId").GetGuid()}/undo",
            new { cells = batch.GetProperty("cells") }).AssertConflictAsync("SLIDE_SIGNED_OFF");
        await admin.UploadAsync(slide.SampleId, ApiFixture.TestImage()).AssertConflictAsync("SLIDE_SIGNED_OFF");
        await admin.PostAsJsonAsync(signOff, new { stateHash }).AssertConflictAsync("SLIDE_SIGNED_OFF");
        Assert.Equal(trail, await AuditTrailAsync(slide));

        await using var connection = fixture.Database.CreateConnection();
        await connection.ExecuteAsync("UPDATE detected_cells SET confidence = 0.76 WHERE id = @id", new { id = slide.CellIds[0] });
        Assert.Equal("MISMATCH", (await admin.GetAsync(integrity).ReadAsync(HttpStatusCode.OK)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task No_answer_or_export_contains_an_embedding()
    {
        var reviewer = await fixture.LoginAsync("Reviewer");
        var slide = await fixture.CreateAnalysedSlideAsync(reviewer);
        await reviewer.PostAsJsonAsync("/api/v1/cells/batch-reclassify",
            new { cells = await reviewer.CellVersionsAsync(slide), newClass = "PLATELET" }).ReadAsync(HttpStatusCode.OK);

        var cells = await reviewer.GetStringAsync($"/api/v1/fields/{slide.FieldId}/cells");
        var similar = await reviewer.GetStringAsync($"/api/v1/cells/{slide.CellIds[0]}/similar");
        var export = await reviewer.GetStringAsync("/api/v1/exports/active-learning");
        using var pdf = PdfDocument.Open(await reviewer.GetByteArrayAsync($"/api/v1/slides/{slide.Id}/report.pdf"));
        var pages = pdf.GetPages().Select(page => page.Text).ToList();

        // each one has the cells, so an empty answer cannot pass
        Assert.Contains($"{slide.CellIds[0]}", cells);
        Assert.NotEmpty(JsonSerializer.Deserialize<JsonElement>(similar).EnumerateArray());
        var lines = export.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToList();
        Assert.Equal(slide.CellIds.Order(), lines.Where(line => line.GetProperty("field_id").GetGuid() == slide.FieldId)
            .Select(line => line.GetProperty("cell_id").GetGuid()).Order());
        Assert.All(pages, page => Assert.Contains("not for diagnosis", page));
        Assert.Contains(slide.SampleId, pages[0]);

        // 0.8414 is sin(1), the first number of the first vector
        Assert.All([cells, similar, export, .. pages], text =>
        {
            Assert.DoesNotContain("embedding", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("0.8414", text);
        });
    }

    // whole rows as text, so any later change to an entry would show
    private async Task<List<string>> AuditTrailAsync(TestSlide slide)
    {
        await using var connection = fixture.Database.CreateConnection();
        return [.. await connection.QueryAsync<string>(
            "SELECT to_jsonb(log)::text FROM hitl_audit_logs log WHERE cell_id = ANY (@ids) ORDER BY reverts_batch_id NULLS FIRST, id",
            new { ids = slide.CellIds })];
    }

    private async Task<List<string?>> FinalClassesAsync(TestSlide slide)
    {
        await using var connection = fixture.Database.CreateConnection();
        return [.. await connection.QueryAsync<string?>(
            "SELECT final_class FROM detected_cells WHERE id = ANY (@ids)", new { ids = slide.CellIds })];
    }
}
