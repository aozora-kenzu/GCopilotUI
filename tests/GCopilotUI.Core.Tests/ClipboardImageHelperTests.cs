using System.Buffers.Binary;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class ClipboardImageHelperTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-clip-{Guid.NewGuid():N}");

    [Fact]
    public void FilterExistingImageFiles_KeepsOnlyExistingSupportedImagesAndDeduplicates()
    {
        Directory.CreateDirectory(_tempRoot);
        var pngPath = Path.Combine(_tempRoot, "shot.png");
        var jpgPath = Path.Combine(_tempRoot, "photo.JPG");
        var csPath = Path.Combine(_tempRoot, "Program.cs");
        var missingPng = Path.Combine(_tempRoot, "missing.png");

        File.WriteAllBytes(pngPath, [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllBytes(jpgPath, [0xFF, 0xD8, 0xFF]);
        File.WriteAllText(csPath, "// code");

        var filtered = ClipboardImageHelper.FilterExistingImageFiles([pngPath, pngPath, jpgPath, csPath, missingPng, ""]);

        Assert.Equal(2, filtered.Count);
        Assert.Contains(Path.GetFullPath(pngPath), filtered);
        Assert.Contains(Path.GetFullPath(jpgPath), filtered);
    }

    [Fact]
    public void IsPngBytes_DetectsValidPngMagicHeaderOnly()
    {
        byte[] validPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
        byte[] invalidBytes = [0x42, 0x4D, 0x36, 0x00, 0x00, 0x00, 0x00, 0x00];

        Assert.True(ClipboardImageHelper.IsPngBytes(validPng));
        Assert.False(ClipboardImageHelper.IsPngBytes(invalidBytes));
        Assert.False(ClipboardImageHelper.IsPngBytes([0x89, 0x50]));
    }

    [Fact]
    public void TryBuildBmpFromDib_BuildsValidBitmapFileHeaderForStandardAndBitfieldsDib()
    {
        // 1x1 32-bit BI_RGB DIB (40-byte BITMAPINFOHEADER + 4-byte pixel)
        var dib32 = new byte[44];
        BinaryPrimitives.WriteInt32LittleEndian(dib32.AsSpan(0, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib32.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(dib32.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib32.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib32.AsSpan(14, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(dib32.AsSpan(16, 4), 0); // BI_RGB

        Assert.True(ClipboardImageHelper.TryBuildBmpFromDib(dib32, out var bmp32));
        Assert.Equal((byte)'B', bmp32[0]);
        Assert.Equal((byte)'M', bmp32[1]);
        Assert.Equal((uint)(14 + dib32.Length), BinaryPrimitives.ReadUInt32LittleEndian(bmp32.AsSpan(2, 4)));
        Assert.Equal(54u, BinaryPrimitives.ReadUInt32LittleEndian(bmp32.AsSpan(10, 4)));

        // 1x1 32-bit BI_BITFIELDS DIB (40-byte header + 12-byte masks + 4-byte pixel)
        var dibBitfields = new byte[56];
        BinaryPrimitives.WriteInt32LittleEndian(dibBitfields.AsSpan(0, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dibBitfields.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(dibBitfields.AsSpan(8, 4), -1); // top-down
        BinaryPrimitives.WriteUInt16LittleEndian(dibBitfields.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dibBitfields.AsSpan(14, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(dibBitfields.AsSpan(16, 4), 3); // BI_BITFIELDS

        Assert.True(ClipboardImageHelper.TryBuildBmpFromDib(dibBitfields, out var bmpBitfields));
        Assert.Equal(66u, BinaryPrimitives.ReadUInt32LittleEndian(bmpBitfields.AsSpan(10, 4)));

        // Buffer terlalu pendek / korup harus ditolak
        Assert.False(ClipboardImageHelper.TryBuildBmpFromDib([1, 2, 3], out _));
    }

    [Fact]
    public void SavePastedImageBytes_CreatesDirectoryWritesPayloadAndAvoidsNameCollisions()
    {
        var pastedDir = Path.Combine(_tempRoot, "data", "pasted-images");
        var payload = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x42 };
        var fixedTime = new DateTimeOffset(2026, 12, 17, 8, 30, 15, 250, TimeSpan.Zero);

        var firstPath = ClipboardImageHelper.SavePastedImageBytes(pastedDir, payload, ".png", fixedTime);
        var secondPath = ClipboardImageHelper.SavePastedImageBytes(pastedDir, payload, ".png", fixedTime);

        Assert.True(File.Exists(firstPath));
        Assert.True(File.Exists(secondPath));
        Assert.NotEqual(firstPath, secondPath);
        Assert.EndsWith(".png", firstPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("-1.png", secondPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(payload, File.ReadAllBytes(firstPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
