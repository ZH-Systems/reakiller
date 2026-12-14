using System.Security.Cryptography;

namespace Transflux.Core;

public static class FfmpegInstallation
{
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Transflux", "tools", "ffmpeg");
    public static string ExecutablePath => Path.Combine(DirectoryPath, "ffmpeg.exe");
    public static string ChecksumPath => Path.Combine(DirectoryPath, "ffmpeg.exe.sha256");

    // As with Ghostscript, require a protected Program Files installation and
    // refuse reparse points. The administrator supplies an independently approved
    // checksum, not a hash calculated from an unreviewed download.
    public static (string Executable, string Hash) Resolve()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("FFmpeg recovery requires Windows.");
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var file in new[] { ExecutablePath, ChecksumPath })
        {
            if (!File.Exists(file)) throw new FileNotFoundException("Install approved FFmpeg and its checksum under " + DirectoryPath);
            for (string? p = file; !string.Equals(p, root, StringComparison.OrdinalIgnoreCase); p = Path.GetDirectoryName(p!))
            {
                if (string.IsNullOrEmpty(p) || (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("FFmpeg installation contains an unsafe path.");
            }
        }
        if (new FileInfo(ChecksumPath).Length > 4096) throw new InvalidDataException("Invalid FFmpeg checksum file.");
        var hash = File.ReadAllText(ChecksumPath).Trim();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid FFmpeg checksum.");
        return (ExecutablePath, hash);
    }

    public static void Verify()
    {
        var (exe, hash) = Resolve();
        using var stream = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("FFmpeg checksum mismatch.");
    }
}
