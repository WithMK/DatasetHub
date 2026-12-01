namespace DatasetHub.Simulator;

// Uncompressed 24-bit BMP: no native graphics dependencies or commercial libraries.
// Deliberately artificial bar, edge, scale and defect patterns for viewer/collector testing.
public static class TestImage
{
    public static byte[] Create(int width, int height, bool csi, bool ng, int position)
    {
        var stride = (width * 3 + 3) & ~3;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'B'); writer.Write((byte)'M'); writer.Write(54 + stride * height);
        writer.Write(0); writer.Write(54); writer.Write(40); writer.Write(width); writer.Write(height);
        writer.Write((short)1); writer.Write((short)24); writer.Write(0); writer.Write(stride * height);
        writer.Write(2835); writer.Write(2835); writer.Write(0); writer.Write(0);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var inside = y > height / 4 && y < height * 3 / 4 && x > width / 12 && x < width * 11 / 12;
                var level = inside ? 130 + (x + y + position * 13) % 65 : 20 + (x + y) % 12;
                var defect = ng && Math.Abs(x - width / 2 - position * 2) < 4 && inside;
                var scale = y < 12 && x % 40 < 2;
                byte r = (byte)(defect ? 250 : scale ? 230 : level);
                byte g = (byte)(defect ? 35 : scale ? 230 : csi && inside ? level / 2 : level);
                byte b = (byte)(defect ? 35 : scale ? 230 : csi && inside ? 255 - level : level);
                writer.Write(b); writer.Write(g); writer.Write(r);
            }
            for (var padding = width * 3; padding < stride; padding++) writer.Write((byte)0);
        }
        return stream.ToArray();
    }
}
