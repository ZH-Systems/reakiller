namespace Transflux.Core;

/// <summary>Shared discovery rules for the CLI and desktop image workspace.</summary>
public static class ImageInputFormats
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".img", ".rvg", ".dcm", ".dic", ".dicom", ".jpg", ".jpeg", ".png", ".bmp", ".cmp", ".pcx", ".tif", ".tiff"
    };

    public const string Extensionless = ".extensionless";

    public static string PickerFilter =>
        "Supported images|" + string.Join(";", Extensions.OrderBy(e => e).Select(e => "*" + e)) +
        ";*.|All files|*.*";

    public static string SelectionExtension(string path) =>
        Path.GetExtension(path) is { Length: > 0 } extension ? extension.ToLowerInvariant() : Extensionless;

    public static bool IsFilterExtension(string extension) =>
        Extensions.Contains(extension) || extension.Equals(Extensionless, StringComparison.OrdinalIgnoreCase);

    public static bool IsSupported(string path)
    {
        if (Extensions.Contains(Path.GetExtension(path))) return true;
        if (Path.HasExtension(path) || !File.Exists(path)) return false;

        try { return IsExtensionlessSignature(ReadSignature(path)); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // Only the verified standard raster formats are admitted without an extension.
    // DICOM and PCX continue to require a supported filename extension.
    public static bool IsExtensionlessSignature(string signature) =>
        signature is "JPEG" or "PNG" or "TIFF" or "BMP";

    public static string ReadSignature(string path)
    {
        Span<byte> buffer = stackalloc byte[132];
        using var input = File.OpenRead(path);
        var count = input.ReadAtLeast(buffer, buffer.Length, throwIfEndOfStream: false);
        if (count >= 3 && buffer[0] == 0xFF && buffer[1] == 0xD8 && buffer[2] == 0xFF)
            return "JPEG";
        if (count >= 4 &&
            (buffer[..4].SequenceEqual("II*\0"u8) ||
             buffer[..4].SequenceEqual("MM\0*"u8)))
            return "TIFF";
        if (count >= 8 && buffer[0] == 137 && buffer[1..8].SequenceEqual("PNG\r\n\u001a\n"u8))
            return "PNG";
        if (count >= 2 && buffer[0] == 0x42 && buffer[1] == 0x4D) return "BMP";
        if (count >= 132 && buffer[128..132].SequenceEqual("DICM"u8)) return "DICOM";
        return "UNKNOWN";
    }
}
