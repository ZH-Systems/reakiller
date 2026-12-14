using System.Buffers.Binary;
using System.Reflection;
using Xunit;

public sealed class TiffJpegRecoveryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepairsOnlyVerified444Sampling(bool explicitTag)
    {
        var input = Fixture(explicitTag);
        var original = (byte[])input.Clone();
        var args = new object[] { input, Array.Empty<byte>() };
        Assert.True((bool)RepairMethod().Invoke(null, args)!);
        Assert.Equal(original, input);
        var repaired = (byte[])args[1];
        int ifd = (int)BinaryPrimitives.ReadUInt32LittleEndian(repaired.AsSpan(4));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(repaired.AsSpan(ifd));
        var tag = Enumerable.Range(0, count).Select(i => ifd + 2 + i * 12)
            .Single(p => BinaryPrimitives.ReadUInt16LittleEndian(repaired.AsSpan(p)) == 530);
        Assert.Equal(new byte[] { 1, 0, 1, 0 }, repaired.AsSpan(tag + 8, 4).ToArray());
        Assert.Equal(original.AsSpan(128).ToArray(), repaired.AsSpan(128, original.Length - 128).ToArray());
    }

    [Fact]
    public void RejectsDifferentSampling()
    {
        var input = Fixture(true);
        input[128 + 13] = 0x22;
        var args = new object[] { input, Array.Empty<byte>() };
        Assert.False((bool)RepairMethod().Invoke(null, args)!);
    }

    private static MethodInfo RepairMethod() => typeof(TransfluxCli).Assembly
        .GetType("TiffJpegRecovery")!.GetMethod("TryRepair", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static byte[] Fixture(bool explicitTag)
    {
        var data = new byte[149];
        data[0] = data[1] = 73;
        void W16(int p, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(p), v);
        void W32(int p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(p), v);
        W16(2, 42); W32(4, 8);
        W16(8, (ushort)(explicitTag ? 6 : 5));
        int p = 10;
        void Entry(ushort tag, ushort type, uint count, uint value)
        { W16(p, tag); W16(p + 2, type); W32(p + 4, count); W32(p + 8, value); p += 12; }
        Entry(259, 3, 1, 7); Entry(262, 3, 1, 6); Entry(273, 4, 1, 128);
        Entry(277, 3, 1, 3); Entry(279, 4, 1, 21);
        if (explicitTag) Entry(530, 3, 2, 0x00020002);
        // Minimal SOF header for metadata inspection, not a complete decodable JPEG.
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 17, 8, 0, 8, 0, 8, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0];
        jpeg.CopyTo(data, 128);
        return data;
    }
}
