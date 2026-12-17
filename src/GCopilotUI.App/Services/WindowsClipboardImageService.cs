using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.Services;

// Membaca gambar dari clipboard Windows (CF_HDROP file gambar, format PNG, maupun CF_DIB/CF_DIBV5) secara 100% portable
public static class WindowsClipboardImageService
{
    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint CfHdrop = 15;
    private const uint CfDibV5 = 17;

    private static readonly Lazy<uint> PngFormatId = new(() => RegisterClipboardFormatW("PNG"));

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr hMem);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    public static IReadOnlyList<string> TryExtractImages(string pastedImagesDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        if (!TryOpenClipboardWithRetry())
        {
            return [];
        }

        try
        {
            // Prioritas 1: File gambar yang disalin dari Windows File Explorer (Ctrl+C pada file gambar)
            if (IsClipboardFormatAvailable(CfHdrop))
            {
                var droppedPaths = ReadDropFilePaths();
                var imageFiles = ClipboardImageHelper.FilterExistingImageFiles(droppedPaths);
                if (imageFiles.Count > 0)
                {
                    return imageFiles;
                }
            }

            // Jika clipboard berisi teks biasa non-kosong (mis. sel Excel/Word), biarkan TextBox menempel teks seperti biasa
            if (HasNonEmptyUnicodeText())
            {
                return [];
            }

            // Prioritas 2: Format PNG langsung (Chrome/Edge "Copy image", Snipping Tool, Discord, dll.)
            var pngFormat = PngFormatId.Value;
            if (pngFormat != 0 && IsClipboardFormatAvailable(pngFormat))
            {
                var pngBytes = ReadGlobalBytes(pngFormat);
                if (pngBytes is not null && ClipboardImageHelper.IsPngBytes(pngBytes))
                {
                    var savedPng = ClipboardImageHelper.SavePastedImageBytes(pastedImagesDirectory, pngBytes, ".png");
                    return [savedPng];
                }
            }

            // Prioritas 3: Bitmap standar Windows CF_DIB (PrintScreen / Snipping Tool / Paint) dan fallback CF_DIBV5
            var dibBytes = (IsClipboardFormatAvailable(CfDib) ? ReadGlobalBytes(CfDib) : null)
                           ?? (IsClipboardFormatAvailable(CfDibV5) ? ReadGlobalBytes(CfDibV5) : null);

            if (dibBytes is not null && ClipboardImageHelper.TryBuildBmpFromDib(dibBytes, out var bmpBytes))
            {
                var convertedPng = TryConvertBmpBytesToPng(bmpBytes);
                if (convertedPng is not null && ClipboardImageHelper.IsPngBytes(convertedPng))
                {
                    var savedPng = ClipboardImageHelper.SavePastedImageBytes(pastedImagesDirectory, convertedPng, ".png");
                    return [savedPng];
                }

                // Fallback aman jika codec BMP Avalonia menolak header tertentu: simpan langsung sebagai .bmp
                var savedBmp = ClipboardImageHelper.SavePastedImageBytes(pastedImagesDirectory, bmpBytes, ".bmp");
                return [savedBmp];
            }

            return [];
        }
        catch
        {
            return [];
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool TryOpenClipboardWithRetry()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                return true;
            }

            Thread.Sleep(15);
        }

        return false;
    }

    private static bool HasNonEmptyUnicodeText()
    {
        if (!IsClipboardFormatAvailable(CfUnicodeText))
        {
            return false;
        }

        var handle = GetClipboardData(CfUnicodeText);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var ptr = GlobalLock(handle);
        if (ptr == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var text = Marshal.PtrToStringUni(ptr);
            return !string.IsNullOrWhiteSpace(text);
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static List<string> ReadDropFilePaths()
    {
        var paths = new List<string>();
        var hDrop = GetClipboardData(CfHdrop);
        if (hDrop == IntPtr.Zero)
        {
            return paths;
        }

        var count = DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
        for (uint i = 0; i < count; i++)
        {
            var len = DragQueryFileW(hDrop, i, null, 0);
            if (len == 0 || len > 32768)
            {
                continue;
            }

            var sb = new StringBuilder((int)len + 1);
            if (DragQueryFileW(hDrop, i, sb, (uint)sb.Capacity) > 0)
            {
                paths.Add(sb.ToString());
            }
        }

        return paths;
    }

    private static byte[]? ReadGlobalBytes(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var rawSize = GlobalSize(handle).ToUInt64();
        if (rawSize == 0 || rawSize > ClipboardImageHelper.MaxClipboardImageBytes)
        {
            return null;
        }

        var ptr = GlobalLock(handle);
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new byte[(int)rawSize];
            Marshal.Copy(ptr, buffer, 0, buffer.Length);
            return buffer;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static byte[]? TryConvertBmpBytesToPng(byte[] bmpBytes)
    {
        try
        {
            using var input = new MemoryStream(bmpBytes, writable: false);
            using var bitmap = new Bitmap(input);
            using var output = new MemoryStream();
            bitmap.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
