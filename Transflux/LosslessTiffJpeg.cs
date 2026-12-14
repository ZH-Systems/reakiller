using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using ImageMagick;
using Transflux.Core;

internal static class LosslessTiffJpeg
{
    // Only accept the observed classic TIFF layout. No guessing for other
    // photometric interpretations, custom colour coefficients or orientations.
    internal static bool TryExtract(byte[] input, out byte[] jpeg, out int width, out int height)
    {
        jpeg = []; width = height = 0;
        if (input.Length < 14 || input.Length > 128 * 1024 * 1024) return false;
        bool le = input[0] == 73 && input[1] == 73;
        if (!le && !(input[0] == 77 && input[1] == 77)) return false;
        ushort U16(int p) => le ? BinaryPrimitives.ReadUInt16LittleEndian(input.AsSpan(p, 2)) : BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(p, 2));
        uint U32(int p) => le ? BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(p, 4)) : BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(p, 4));
        if (U16(2) != 42 || U32(4) < 8 || U32(4) > input.Length - 2) return false;
        int ifd = (int)U32(4), count = U16(ifd);
        if ((long)ifd + 2 + count * 12L + 4 > input.Length || U32(ifd + 2 + count * 12) != 0) return false;
        var tags = new Dictionary<ushort, int>();
        for (int i = 0; i < count; i++)
        {
            int p = ifd + 2 + 12 * i;
            if (!tags.TryAdd(U16(p), p)) return false;
        }
        uint? Scalar(ushort tag)
        {
            if (!tags.TryGetValue(tag, out int p) || U32(p + 4) != 1) return null;
            return U16(p + 2) switch { 3 => U16(p + 8), 4 => U32(p + 8), _ => null };
        }
        if (Scalar(259) != 7 || Scalar(262) != 6 || Scalar(277) != 3 ||
            (tags.ContainsKey(274) && Scalar(274) != 1) ||
            (tags.ContainsKey(284) && Scalar(284) != 1) ||
            new ushort[] { 320, 322, 323, 324, 325, 330, 338, 347, 529, 532, 34675 }.Any(tags.ContainsKey)) return false;
        var w = Scalar(256); var h = Scalar(257);
        if (w is null || h is null || w == 0 || h == 0 || w > 8192 || h > 8192 || (ulong)w.Value * h.Value > 16_000_000 ||
            Scalar(278) is not uint rows || rows < h.Value) return false;
        if (!tags.TryGetValue(258, out int bits) || U16(bits + 2) != 3 || U32(bits + 4) != 3 ||
            U32(bits + 8) > input.Length - 6) return false;
        int bp = (int)U32(bits + 8);
        if (U16(bp) != 8 || U16(bp + 2) != 8 || U16(bp + 4) != 8) return false;
        var offset = Scalar(273); var length = Scalar(279);
        if (offset is null || length is null || length < 4 || (ulong)offset.Value + length.Value > (ulong)input.Length) return false;
        var strip = input.AsSpan((int)offset.Value, (int)length.Value);
        if (!IsSupportedSof(strip, (int)w.Value, (int)h.Value)) return false;
        width = (int)w.Value; height = (int)h.Value; jpeg = strip.ToArray();
        return true;
    }

    internal static bool IsSupportedSof(ReadOnlySpan<byte> jpeg, int width, int height)
    {
        if (jpeg.Length < 4 || jpeg[0] != 255 || jpeg[1] != 216) return false;
        int p = 2;
        while (p < jpeg.Length)
        {
            if (jpeg[p++] != 255) return false;
            while (p < jpeg.Length && jpeg[p] == 255) p++;
            if (p >= jpeg.Length) return false;
            byte marker = jpeg[p++];
            if (marker is 0xda or 0xd9 or 0x00 or 0xd8 or 0x01 || marker >= 0xd0 && marker <= 0xd7) return false;
            if (p + 2 > jpeg.Length) return false;
            int size = BinaryPrimitives.ReadUInt16BigEndian(jpeg.Slice(p, 2));
            if (size < 2 || size > jpeg.Length - p) return false;
            if (marker == 0xc3)
                return size == 17 && jpeg[p + 2] == 8 &&
                    BinaryPrimitives.ReadUInt16BigEndian(jpeg.Slice(p + 3, 2)) == height &&
                    BinaryPrimitives.ReadUInt16BigEndian(jpeg.Slice(p + 5, 2)) == width &&
                    jpeg[p + 7] == 3 && jpeg[p + 8] == 1 && jpeg[p + 11] == 2 && jpeg[p + 14] == 3 &&
                    jpeg[p + 9] == 0x11 && jpeg[p + 12] == 0x11 && jpeg[p + 15] == 0x11;
            if (marker >= 0xc0 && marker <= 0xcf && marker is not (0xc4 or 0xc8 or 0xcc)) return false;
            p += size;
        }
        return false;
    }

    // Explicitly configured, independently approved decoder; never search PATH.
    // The raw FFmpeg SOF3 output is not automatically trusted as clinical RGB.
    // Keep this fallback opt-in until colour fidelity is independently validated.
    internal static bool TryRead(MagickImageCollection pages, string path)
    {
        if (Environment.GetEnvironmentVariable("TRANSFLUX_ENABLE_SOF3_RECOVERY") != "1") return false;
        if (new FileInfo(path).Length > 128L * 1024 * 1024 ||
            !TryExtract(File.ReadAllBytes(path), out var jpeg, out int width, out int height)) return false;
        string? exe = Environment.GetEnvironmentVariable("TRANSFLUX_FFMPEG_PATH");
        string? hash = Environment.GetEnvironmentVariable("TRANSFLUX_FFMPEG_SHA256");
        if (exe is null || !Path.IsPathFullyQualified(exe) || hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("SOF3 recovery requires an approved absolute FFmpeg path and SHA-256.");
        using var executable = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(SHA256.HashData(executable)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SOF3 recovery decoder hash mismatch.");
        var dir = Directory.CreateTempSubdirectory("transflux-sof3-").FullName;
        try
        {
            string source = Path.Combine(dir, "input.jpg"), output = Path.Combine(dir, "output.png");
            File.WriteAllBytes(source, jpeg);
            var start = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { "-nostdin", "-v", "error", "-xerror", "-protocol_whitelist", "file",
                "-threads", "1", "-f", "mjpeg", "-i", source, "-map", "0:v:0", "-frames:v", "1",
                "-an", "-sn", "-dn", "-threads", "1", "-pix_fmt", "rgb24", "-f", "image2", output })
                start.ArgumentList.Add(arg);
            using var job = OperatingSystem.IsWindows() ? WindowsProcessJob.Create(512L * 1024 * 1024, 1) : null;
            using var process = Process.Start(start) ?? throw new IOException("Unable to start SOF3 decoder.");
            try
            {
                job?.Assign(process);
                var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
                var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                var timer = Stopwatch.StartNew();
                while (!process.WaitForExit(100))
                {
                    process.Refresh();
                    if (timer.Elapsed > TimeSpan.FromSeconds(30) || process.PrivateMemorySize64 > 512L * 1024 * 1024 ||
                        (File.Exists(output) && new FileInfo(output).Length > 64L * 1024 * 1024))
                        throw new InvalidDataException("SOF3 decoder exceeded resource limits.");
                }
                Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
                if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length > 64L * 1024 * 1024)
                    throw new InvalidDataException("SOF3 decoder failed.");
                using var image = new MagickImage(output);
                if (image.Width != (uint)width || image.Height != (uint)height || image.Depth != 8)
                    throw new InvalidDataException("SOF3 output dimensions or depth mismatch.");
                pages.Clear();
                pages.Add(image.Clone());
                return true;
            }
            finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); } }
        }
        finally { Directory.Delete(dir, true); }
    }
}
