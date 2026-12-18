using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;

namespace WaveCursor.Tests
{
    internal static class TestImages
    {
        public static byte[] Png(int w, int h, Color fill, Rectangle? only = null)
        {
            using (var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    using (var brush = new SolidBrush(fill))
                        g.FillRectangle(brush, only ?? new Rectangle(0, 0, w, h));
                }
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
            }
        }

        public static ZipArchive Zip(params (string name, byte[] data)[] entries)
        {
            var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                foreach (var (name, data) in entries)
                {
                    ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                    using (Stream s = entry.Open()) s.Write(data, 0, data.Length);
                }
            stream.Position = 0;
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }

        public static int Width(byte[] png) { return png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]; }
    }
}
