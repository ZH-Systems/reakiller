using ImageMagick;
using Transflux.Core;
using Xunit;

public sealed class ExtensionlessImageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "Transflux-extensionless", Guid.NewGuid().ToString("N"));
    private string Input => Path.Combine(root, "input");
    private string Output => Path.Combine(root, "output");

    public ExtensionlessImageTests() => Directory.CreateDirectory(Input);
    public void Dispose() => Directory.Delete(root, true);

    private string WriteImage(string name, MagickFormat format)
    {
        var path = Path.Combine(Input, name);
        using var image = new MagickImage(MagickColors.DarkGray, 32, 24);
        image.Write(path, format);
        return path;
    }

    [Theory]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.Png)]
    [InlineData(MagickFormat.Tiff)]
    [InlineData(MagickFormat.Bmp)]
    public async Task ExplicitExtensionlessImagesConvertAndKeepOriginal(MagickFormat format)
    {
        var source = WriteImage("183a0123456789", format);
        var original = File.ReadAllBytes(source);
        Assert.True(ImageInputFormats.IsSupported(source));

        var exit = await TransfluxCli.RunAsync(["convert", source, "--output", Output]);

        Assert.Equal(0, exit);
        using var converted = new MagickImage(Path.Combine(Output, "183a0123456789_extensionless.png"));
        Assert.Equal(32u, converted.Width);
        Assert.Equal(24u, converted.Height);
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public async Task FolderScanFiltersAndPreservesHashNames()
    {
        WriteImage("jpeg_hash", MagickFormat.Jpeg);
        WriteImage("png_hash", MagickFormat.Png);
        WriteImage("tiff_hash", MagickFormat.Tiff);
        WriteImage("ordinary.jpg", MagickFormat.Jpeg);
        File.WriteAllText(Path.Combine(Input, "not_an_image"), "Not an image");
        WriteImage("unsupported.bin", MagickFormat.Png);
        var nested = Directory.CreateDirectory(Path.Combine(Input, "nested")).FullName;
        using (var image = new MagickImage(MagickColors.White, 16, 8))
            image.Write(Path.Combine(nested, "nested_hash"), MagickFormat.Png);

        var exit = await TransfluxCli.RunAsync(["convert", Input, "--output", Output, "--recursive",
            "--include-ext", "extensionless", "--name-pattern", "{name}"]);
        Assert.Equal(0, exit);
        Assert.Equal(4, Directory.GetFiles(Output, "*.png", SearchOption.AllDirectories).Length);
        Assert.True(File.Exists(Path.Combine(Output, "jpeg_hash.png")));
        Assert.True(File.Exists(Path.Combine(Output, "png_hash.png")));
        Assert.True(File.Exists(Path.Combine(Output, "tiff_hash.png")));
        Assert.True(File.Exists(Path.Combine(Output, "nested", "nested_hash.png")));

        var excluded = Path.Combine(root, "excluded");
        exit = await TransfluxCli.RunAsync(["convert", Input, "--output", excluded, "--recursive",
            "--exclude-ext", "extensionless"]);
        Assert.Equal(0, exit);
        Assert.Single(Directory.GetFiles(excluded, "*.png", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(excluded, "ordinary_jpg.png")));
    }

    [Fact]
    public async Task ExplicitSelectionAndJpgOutputWorkWithoutExtensions()
    {
        var source = WriteImage("first_hash", MagickFormat.Png);
        var second = WriteImage("second_hash", MagickFormat.Tiff);
        WriteImage("ignored_hash", MagickFormat.Jpeg);
        var list = Path.Combine(root, "selection.txt");
        File.WriteAllLines(list, [source, second]);

        var exit = await TransfluxCli.RunAsync(["convert", source, "--files-from", list,
            "--output", Output, "--format", "jpg", "--name-pattern", "{name}"]);
        Assert.Equal(0, exit);
        Assert.Equal(2, Directory.GetFiles(Output, "*.jpg").Length);
        using var converted = new MagickImage(Path.Combine(Output, "second_hash.jpg"));
        Assert.Equal(32u, converted.Width);
        Assert.Equal(24u, converted.Height);
    }

    [Fact]
    public async Task UnknownAndTruncatedExtensionlessFilesAreNotDeleted()
    {
        var unknown = Path.Combine(Input, "unknown");
        File.WriteAllText(unknown, "Unrecognized payload");
        Assert.False(ImageInputFormats.IsSupported(unknown));
        Assert.NotEqual(0, await TransfluxCli.RunAsync(["convert", unknown, "--output", Output]));

        var corrupt = Path.Combine(Input, "corrupt");
        byte[] header = [137, 80, 78, 71, 13, 10, 26, 10];
        File.WriteAllBytes(corrupt, header);
        Assert.True(ImageInputFormats.IsSupported(corrupt));
        Assert.NotEqual(0, await TransfluxCli.RunAsync(["convert", corrupt, "--in-place"]));
        Assert.Equal(header, File.ReadAllBytes(corrupt));
        Assert.False(File.Exists(Path.Combine(Input, "corrupt_extensionless.png")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecognizesBothClassicTiffByteOrders(bool bigEndian)
    {
        var path = Path.Combine(Input, "tiff_header");
        File.WriteAllBytes(path, bigEndian ? new byte[] { 77, 77, 0, 42 } : new byte[] { 73, 73, 42, 0 });
        Assert.Equal("TIFF", ImageInputFormats.ReadSignature(path));
        Assert.True(ImageInputFormats.IsSupported(path));
    }

    [Fact]
    public async Task BigEndianUncompressedGrayscaleTiffConverts()
    {
        // Synthetic 4x3, 8-bit BlackIsZero TIFF, with big-endian IFD.
        var source = Path.Combine(Input, "grayscale_hash");
        var original = Convert.FromBase64String("TU0AKgAAAAgACQEAAAQAAAABAAAABAEBAAQAAAABAAAAAwECAAMAAAABAAgAAAEDAAMAAAABAAEAAAEGAAMAAAABAAEAAAERAAQAAAABAAAAegEVAAMAAAABAAEAAAEWAAQAAAABAAAAAwEXAAQAAAABAAAADAAAAAAAIEBggKDA4P9QeLQ=");
        File.WriteAllBytes(source, original);

        Assert.Equal(0, await TransfluxCli.RunAsync(["convert", source, "--output", Output]));
        using var converted = new MagickImage(Path.Combine(Output, "grayscale_hash_extensionless.png"));
        Assert.Equal(4u, converted.Width);
        Assert.Equal(3u, converted.Height);
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public void PartialPngSignatureIsNotRecognized()
    {
        var path = Path.Combine(Input, "partial");
        File.WriteAllBytes(path, [137, 80, 78, 71, 0, 0, 0, 0]);
        Assert.False(ImageInputFormats.IsSupported(path));
    }
}
