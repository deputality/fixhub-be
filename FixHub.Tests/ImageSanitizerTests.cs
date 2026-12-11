using FixHub.Api.Common;
using FixHub.Api.Services;
using Xunit;

namespace FixHub.Tests;

public class ImageSanitizerTests
{
    // JPEG: SOI, APP0 (JFIF), APP1 (EXIF с GPS и поворотом), COM, SOS + данные, EOI
    private static byte[] Jpeg(bool withExif, int orientation = 6)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        bytes.AddRange(new byte[] { 0xFF, 0xE0, 0x00, 0x06, (byte)'J', (byte)'F', (byte)'I', (byte)'F' });

        if (withExif)
        {
            // Exif\0\0 + MM + 42 + IFD0@8 + 1 тег Orientation + «секретные» байты, имитирующие GPS
            var exif = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0x00, 0x2A, 0, 0, 0, 8,
                0x00, 0x01, 0x01, 0x12, 0x00, 0x03, 0, 0, 0, 1, 0x00, (byte)orientation, 0, 0, 0, 0, 0, 0 };
            exif.AddRange(System.Text.Encoding.ASCII.GetBytes("GPSLATITUDE-SECRET"));
            var length = exif.Count + 2;
            bytes.AddRange(new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length });
            bytes.AddRange(exif);
        }

        bytes.AddRange(new byte[] { 0xFF, 0xFE, 0x00, 0x06, (byte)'t', (byte)'e', (byte)'s', (byte)'t' });
        bytes.AddRange(new byte[] { 0xFF, 0xDA, 0x00, 0x04, 0x01, 0x02, 0x11, 0x22, 0x33, 0xFF, 0xD9 });
        return bytes.ToArray();
    }

    private static bool Contains(byte[] data, string text) =>
        System.Text.Encoding.Latin1.GetString(data).Contains(text);

    [Fact]
    public void Jpeg_loses_gps_and_comments_but_keeps_orientation()
    {
        var clean = ImageSanitizer.Clean(Jpeg(withExif: true, orientation: 6), ".jpg");

        Assert.NotNull(clean);
        Assert.False(Contains(clean!, "GPSLATITUDE-SECRET"));
        Assert.False(Contains(clean!, "test"));
        Assert.True(Contains(clean!, "JFIF"));
        // остался минимальный EXIF только с поворотом 6
        Assert.True(Contains(clean!, "Exif"));
        Assert.Equal(0xFF, clean![0]);
        Assert.Equal(0xD8, clean[1]);
        Assert.Equal(0xD9, clean[^1]);
    }

    [Fact]
    public void Jpeg_without_exif_stays_valid()
    {
        var clean = ImageSanitizer.Clean(Jpeg(withExif: false), ".jpg");

        Assert.NotNull(clean);
        Assert.False(Contains(clean!, "Exif"));
    }

    [Fact]
    public void Truncated_or_fake_jpeg_is_rejected()
    {
        Assert.Null(ImageSanitizer.Clean(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x20, 0x01 }, ".jpg"));
        Assert.Null(ImageSanitizer.Clean(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, ".jpg"));
    }

    private static byte[] PngChunk(string type, byte[] data)
    {
        var bytes = new List<byte> { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length };
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(type));
        bytes.AddRange(data);
        bytes.AddRange(new byte[] { 0, 0, 0, 0 }); // CRC не проверяется
        return bytes.ToArray();
    }

    [Fact]
    public void Png_loses_text_and_exif_chunks()
    {
        var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        png.AddRange(PngChunk("IHDR", new byte[13]));
        png.AddRange(PngChunk("tEXt", System.Text.Encoding.ASCII.GetBytes("Comment\0SECRET-TEXT")));
        png.AddRange(PngChunk("eXIf", System.Text.Encoding.ASCII.GetBytes("SECRET-EXIF")));
        png.AddRange(PngChunk("IDAT", new byte[] { 1, 2, 3 }));
        png.AddRange(PngChunk("IEND", Array.Empty<byte>()));
        png.AddRange(System.Text.Encoding.ASCII.GetBytes("TRAILING-GARBAGE"));

        var clean = ImageSanitizer.Clean(png.ToArray(), ".png");

        Assert.NotNull(clean);
        Assert.False(Contains(clean!, "SECRET-TEXT"));
        Assert.False(Contains(clean!, "SECRET-EXIF"));
        Assert.False(Contains(clean!, "TRAILING-GARBAGE"));
        Assert.True(Contains(clean!, "IDAT"));
    }

    [Fact]
    public void Png_without_iend_is_rejected()
    {
        var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        png.AddRange(PngChunk("IHDR", new byte[13]));

        Assert.Null(ImageSanitizer.Clean(png.ToArray(), ".png"));
    }

    [Theory]
    [InlineData("/uploads/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("/uploads/a.jpg", true)]
    [InlineData("http://evil.com/a.jpg", false)]
    [InlineData("https://evil.com/pixel.png", false)]
    [InlineData("//evil.com/a.jpg", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/uploads/../private-uploads/x.pdf", false)]
    [InlineData("/uploads/a.jpg?x=1", false)]
    [InlineData("/uploads//evil.com/a.jpg", false)]
    [InlineData("/uploads/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Upload_url_accepts_only_own_files(string? url, bool expected) =>
        Assert.Equal(expected, UploadUrls.IsValid(url));
}
