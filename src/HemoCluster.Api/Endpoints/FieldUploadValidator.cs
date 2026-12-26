namespace HemoCluster.Api.Endpoints;

internal static class FieldUploadValidator
{
    public const long MaxFileBytes = 20 * 1024 * 1024;
    private const int MaxSampleIdLength = 128;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    private static readonly Dictionary<string, byte[]> SignaturesByExtension = new()
    {
        [".png"] = PngSignature,
        [".jpg"] = JpegSignature,
        [".jpeg"] = JpegSignature
    };

    public static async Task<Dictionary<string, string[]>> ValidateAsync(
        string? externalSampleId,
        double? umPerPixel,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(externalSampleId)
            || externalSampleId.Length > MaxSampleIdLength
            || externalSampleId.Any(char.IsControl))
        {
            errors["externalSampleId"] = [$"Required, at most {MaxSampleIdLength} characters, no control characters."];
        }

        // postgres treats nan as greater than zero, so the check constraint would let it through
        if (umPerPixel is not > 0 || !double.IsFinite(umPerPixel.Value))
        {
            errors["umPerPixel"] = ["Required, must be a finite number greater than zero."];
        }

        if (await ValidateFileAsync(file, cancellationToken) is { } fileError)
        {
            errors["file"] = [fileError];
        }

        return errors;
    }

    private static async Task<string?> ValidateFileAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return "A non-empty image file is required.";
        }

        if (file.Length > MaxFileBytes)
        {
            return $"The file must not exceed {MaxFileBytes / (1024 * 1024)} MB.";
        }

        if (!SignaturesByExtension.TryGetValue(NormalizedExtension(file), out var signature))
        {
            return "Only .png, .jpg and .jpeg files are accepted.";
        }

        // extensions are client-controlled, so check the leading bytes as well
        var header = new byte[signature.Length];
        await using var stream = file.OpenReadStream();
        await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);

        return header.AsSpan().SequenceEqual(signature) ? null : "The file content does not match its extension.";
    }

    public static string NormalizedExtension(IFormFile file) =>
        Path.GetExtension(file.FileName).ToLowerInvariant();
}
