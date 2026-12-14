using System.Buffers.Binary;
using ImageMagick;

// Conservative recovery for classic, single-page JPEG-in-TIFF files.
// Never change the source or guess the sampling from the exception alone.
internal static class TiffJpegRecovery
{
    internal static bool TryRepair(byte[] input, out byte[] repaired)
    {
        repaired = [];
        if (input.Length < 14 || input.Length > 128 * 1024 * 1024) return false;
        bool le = input[0] == 73 && input[1] == 73;
        if (!le && !(input[0] == 77 && input[1] == 77)) return false;
        ushort U16(int p) => le ? BinaryPrimitives.ReadUInt16LittleEndian(input.AsSpan(p, 2)) : BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(p, 2));
        uint U32(int p) => le ? BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(p, 4)) : BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(p, 4));
        void W16(byte[] b, int p, ushort v) { if (le) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(p, 2), v); else BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(p, 2), v); }
        void W32(byte[] b, int p, uint v) { if (le) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(p, 4), v); else BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p, 4), v); }
        if (U16(2) != 42 || U32(4) > input.Length - 2 || U32(4) < 8) return false;
        int ifd = (int)U32(4), count = U16(ifd);
        if (count == 0 || count == ushort.MaxValue || (long)ifd + 2 + count * 12L + 4 > input.Length) return false;
        if (U32(ifd + 2 + count * 12) != 0) return false;
        var entries = new SortedDictionary<ushort, int>();
        for (int i = 0; i < count; i++)
        {
            int p = ifd + 2 + i * 12;
            if (!entries.TryAdd(U16(p), p)) return false;
        }
        uint? Scalar(ushort tag)
        {
            if (!entries.TryGetValue(tag, out int p) || U32(p + 4) != 1) return null;
            return U16(p + 2) switch { 3 => U16(p + 8), 4 => U32(p + 8), _ => null };
        }
        if (Scalar(259) != 7 || Scalar(262) != 6 || Scalar(277) != 3 || entries.ContainsKey(330) || entries.ContainsKey(324) || entries.ContainsKey(325)) return false;
        var offset = Scalar(273); var length = Scalar(279);
        if (offset is null || length is null || length < 4 || (ulong)offset.Value + length.Value > (ulong)input.Length) return false;
        // Only repair the reported 1,1 vs 2,2 case, and only after checking all
        // three JPEG component sampling factors in the actual strip header.
        if (!Is444(input.AsSpan((int)offset.Value, (int)length.Value))) return false;
        if (entries.TryGetValue(530, out int existing))
        {
            if (U16(existing + 2) != 3 || U32(existing + 4) != 2 || U16(existing + 8) != 2 || U16(existing + 10) != 2) return false;
            repaired = (byte[])input.Clone();
            W16(repaired, existing + 8, 1); W16(repaired, existing + 10, 1);
            return true;
        }
        // Missing tag defaults to 2,2. Append a sorted replacement IFD so all
        // existing absolute strip and metadata offsets remain unchanged.
        int start = (input.Length + 1) & ~1;
        repaired = new byte[start + 2 + (count + 1) * 12 + 4];
        input.CopyTo(repaired, 0);
        W32(repaired, 4, (uint)start); W16(repaired, start, (ushort)(count + 1));
        entries.Add(530, -1);
        int dest = start + 2;
        foreach (var entry in entries)
        {
            if (entry.Value >= 0) Buffer.BlockCopy(input, entry.Value, repaired, dest, 12);
            else { W16(repaired, dest, 530); W16(repaired, dest + 2, 3); W32(repaired, dest + 4, 2); W16(repaired, dest + 8, 1); W16(repaired, dest + 10, 1); }
            dest += 12;
        }
        return true;
    }

    private static bool Is444(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xff || jpeg[1] != 0xd8) return false;
        int p = 2;
        while (p < jpeg.Length)
        {
            if (jpeg[p++] != 0xff) return false;
            while (p < jpeg.Length && jpeg[p] == 0xff) p++;
            if (p >= jpeg.Length) return false;
            byte marker = jpeg[p++];
            if (marker is 0xda or 0xd9 or 0x00 or 0xd8 or 0x01 || marker >= 0xd0 && marker <= 0xd7) return false;
            if (p + 2 > jpeg.Length) return false;
            int size = BinaryPrimitives.ReadUInt16BigEndian(jpeg.Slice(p, 2));
            if (size < 2 || size > jpeg.Length - p) return false;
            if (marker is 0xc0 or 0xc1 or 0xc2)
                return size == 17 && jpeg[p + 7] == 3 && jpeg[p + 9] == 0x11 && jpeg[p + 12] == 0x11 && jpeg[p + 15] == 0x11;
            p += size;
        }
        return false;
    }

    internal static bool Read(MagickImageCollection pages, string path, MagickReadSettings settings)
    {
        try { pages.Read(path, settings); return false; }
        catch (MagickCoderErrorException ex) when (
            ex.Message.Contains("Improper JPEG sampling factors 1,1", StringComparison.OrdinalIgnoreCase) &&
            ex.Message.Contains("Apparently should be 2,2", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("Unsupported JPEG process: SOF type 0xc3", StringComparison.OrdinalIgnoreCase))
        {
            if (LosslessTiffJpeg.TryRead(pages, path)) return true;
            if (new FileInfo(path).Length > 128L * 1024 * 1024 || !TryRepair(File.ReadAllBytes(path), out var corrected))
                throw new InvalidDataException("TIFF sampling recovery could not verify this layout. For SOF3 recovery, an approved decoder and explicit opt-in are required.", ex);
            pages.Clear();
            using var stream = new MemoryStream(corrected, writable: false);
            pages.Read(stream, settings);
            if (pages.Count != 1) throw new InvalidDataException("Recovered TIFF did not contain exactly one page.");
            return true;
        }
    }
}
