using System.Buffers.Binary;
using System.Reflection;
using Xunit;

public sealed class LosslessTiffJpegTests
{
    [Theory]
    [InlineData(0xc3, 1280, true)]
    [InlineData(0xc0, 1280, false)]
    [InlineData(0xc3, 1279, false)]
    public void ExtractsOnlySupportedLosslessJpeg(int marker, int jpegWidth, bool expected)
    {
        byte[] jpeg = [255,216,255,(byte)marker,0,17,8,2,208,
            (byte)(jpegWidth >> 8),(byte)jpegWidth,3,1,17,0,2,17,1,3,17,1,255,217];
        var input = new byte[256 + jpeg.Length];
        input[0] = input[1] = 73;
        void W16(int p, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(input.AsSpan(p), v);
        void W32(int p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p), v);
        W16(2, 42); W32(4, 8); W16(8, 10);
        int p = 10;
        void Entry(ushort tag, ushort type, uint count, uint value)
        { W16(p, tag); W16(p + 2, type); W32(p + 4, count); W32(p + 8, value); p += 12; }
        Entry(256,4,1,1280); Entry(257,4,1,720); Entry(258,3,3,200);
        Entry(259,3,1,7); Entry(262,3,1,6); Entry(273,4,1,256);
        Entry(277,3,1,3); Entry(278,4,1,720); Entry(279,4,1,(uint)jpeg.Length);
        Entry(284,3,1,1);
        W16(200,8); W16(202,8); W16(204,8);
        jpeg.CopyTo(input,256);
        var original = (byte[])input.Clone();
        var method = typeof(TransfluxCli).Assembly.GetType("LosslessTiffJpeg")!
            .GetMethod("TryExtract", BindingFlags.NonPublic | BindingFlags.Static)!;
        object[] args = [input, Array.Empty<byte>(), 0, 0];
        Assert.Equal(expected, (bool)method.Invoke(null,args)!);
        Assert.Equal(original,input);
        if (expected)
        {
            Assert.Equal(jpeg,(byte[])args[1]);
            Assert.Equal(1280,(int)args[2]);
            Assert.Equal(720,(int)args[3]);
        }
    }
}
