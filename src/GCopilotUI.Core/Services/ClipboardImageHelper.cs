using System.Buffers.Binary;
using System.Globalization;

namespace GCopilotUI.Core.Services;

// Utilitas murni (offline-testable) untuk validasi gambar clipboard, konversi CF_DIB ke BMP, dan penyimpanan portable
public static class ClipboardImageHelper
{
    public const int MaxClipboardImageBytes = 20 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
    };

    public static bool IsSupportedImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var ext = Path.GetExtension(path.Trim());
        return !string.IsNullOrWhiteSpace(ext) && SupportedImageExtensions.Contains(ext);
    }

    public static List<string> FilterExistingImageFiles(IEnumerable<string>? paths)
    {
        var results = new List<string>();
        if (paths is null)
        {
            return results;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (!IsSupportedImageFile(trimmed) || !File.Exists(trimmed))
            {
                continue;
            }

            var full = Path.GetFullPath(trimmed);
            if (seen.Add(full))
            {
                results.Add(full);
            }
        }

        return results;
    }

    public static bool IsPngBytes(ReadOnlySpan<byte> data)
    {
        return data.Length >= PngSignature.Length && data[..PngSignature.Length].SequenceEqual(PngSignature);
    }

    // Membungkus blok memori Windows CF_DIB / CF_DIBV5 dengan 14-byte BITMAPFILEHEADER agar menjadi file BMP valid
    public static bool TryBuildBmpFromDib(ReadOnlySpan<byte> dibBytes, out byte[] bmpBytes)
    {
        bmpBytes = [];
        if (dibBytes.Length < 40 || dibBytes.Length > MaxClipboardImageBytes)
        {
            return false;
        }

        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dibBytes[..4]);
        if (headerSize < 40 || headerSize > dibBytes.Length)
        {
            return false;
        }

        var width = BinaryPrimitives.ReadInt32LittleEndian(dibBytes.Slice(4, 4));
        var height = BinaryPrimitives.ReadInt32LittleEndian(dibBytes.Slice(8, 4));
        var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dibBytes.Slice(14, 2));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.Slice(16, 4));
        var colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.Slice(32, 4));

        if (width <= 0 || height == 0 || bitCount is not (1 or 4 or 8 or 16 or 24 or 32))
        {
            return false;
        }

        long colorTableBytes;
        if (bitCount <= 8)
        {
            var entries = colorsUsed > 0 ? colorsUsed : (1u << bitCount);
            colorTableBytes = (long)entries * 4L;
        }
        else if (headerSize == 40 && compression == 3)
        {
            // BI_BITFIELDS pada BITMAPINFOHEADER menyertakan 3 DWORD color mask (R, G, B) tepat setelah header
            colorTableBytes = 12L;
        }
        else if (colorsUsed > 0)
        {
            colorTableBytes = (long)colorsUsed * 4L;
        }
        else
        {
            colorTableBytes = 0L;
        }

        var pixelDataOffset = 14L + headerSize + colorTableBytes;
        var totalSize = 14L + dibBytes.Length;
        if (pixelDataOffset > totalSize || totalSize > int.MaxValue)
        {
            return false;
        }

        bmpBytes = new byte[totalSize];
        bmpBytes[0] = (byte)'B';
        bmpBytes[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmpBytes.AsSpan(2, 4), (uint)totalSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bmpBytes.AsSpan(6, 4), 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(bmpBytes.AsSpan(10, 4), (uint)pixelDataOffset);
        dibBytes.CopyTo(bmpBytes.AsSpan(14));
        return true;
    }

    public static string SavePastedImageBytes(
        string targetDirectory,
        ReadOnlySpan<byte> imageBytes,
        string extension = ".png",
        DateTimeOffset? timestampUtc = null)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            throw new ArgumentException("Target directory cannot be empty.", nameof(targetDirectory));
        }

        if (imageBytes.IsEmpty)
        {
            throw new ArgumentException("Image payload cannot be empty.", nameof(imageBytes));
        }

        Directory.CreateDirectory(targetDirectory);

        var normalizedExt = NormalizeExtension(extension);
        var stamp = (timestampUtc ?? DateTimeOffset.UtcNow).ToLocalTime()
            .ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);

        var baseName = $"clipboard-{stamp}";
        var targetPath = Path.Combine(targetDirectory, baseName + normalizedExt);
        var suffix = 1;
        while (File.Exists(targetPath))
        {
            targetPath = Path.Combine(targetDirectory, $"{baseName}-{suffix}{normalizedExt}");
            suffix++;
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, imageBytes);
            File.Move(tempPath, targetPath, overwrite: true);
            return targetPath;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Abaikan kegagalan pembersihan file sementara
                }
            }
        }
    }

    private static string NormalizeExtension(string? rawExtension)
    {
        var ext = (rawExtension ?? ".png").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext))
        {
            return ".png";
        }

        if (!ext.StartsWith('.'))
        {
            ext = "." + ext;
        }

        return SupportedImageExtensions.Contains(ext) ? ext : ".png";
    }
}
