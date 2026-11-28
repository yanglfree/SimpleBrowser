using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DrawingSize = System.Drawing.Size;

namespace ZhuoBrowser.App;

/// <summary>
/// Window capture that includes the WebView2 surface. WPF's RenderTargetBitmap cannot see an
/// HwndHost child, and a WPF Popup is a separate HWND, so the smoke test uses a screen copy when
/// the window is foreground and falls back to DWM composition when it is not.
/// </summary>
public static class ScreenCapture
{
    private const uint PwRenderFullContent = 0x00000002;

    public static bool TryCapture(Window window, string path) =>
        TryCapturePrintWindow(window, path) || TryCaptureScreen(window, path);

    /// <summary>
    /// Captures a WPF Popup's own HWND. Toolbar panels and flyouts live in a separate layered
    /// window, so the main window's capture cannot include them.
    /// </summary>
    public static bool TryCapturePopup(System.Windows.Controls.Primitives.Popup popup, string path)
    {
        if (popup.Child is not { } child)
        {
            return false;
        }

        if (PresentationSource.FromVisual(child) is not HwndSource source || source.Handle == IntPtr.Zero)
        {
            return false;
        }

        if (!GetWindowRect(source.Handle, out var rect) || rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        try
        {
            using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var hdc = graphics.GetHdc();
                try
                {
                    if (!PrintWindow(source.Handle, hdc, PwRenderFullContent))
                    {
                        return false;
                    }
                }
                finally
                {
                    graphics.ReleaseHdc(hdc);
                }
            }

            return Save(bitmap, path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Screen copy: the only mode that also captures toolbar flyouts/panels, because a WPF Popup
    /// lives in its own HWND. Requires the window to be visible and not covered.
    /// </summary>
    public static bool TryCaptureScreen(Window window, string path)
    {
        if (!TryGetWindowRect(window, out var rect))
        {
            return false;
        }

        try
        {
            using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(
                    rect.Left, rect.Top, 0, 0,
                    new DrawingSize(rect.Width, rect.Height),
                    CopyPixelOperation.SourceCopy);
            }

            return Save(bitmap, path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Occlusion-safe capture of the window itself (flyouts are not included).</summary>
    public static bool TryCapturePrintWindow(Window window, string path)
    {
        if (!TryGetWindowRect(window, out var rect))
        {
            return false;
        }

        var handle = new WindowInteropHelper(window).Handle;
        try
        {
            using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var hdc = graphics.GetHdc();
                try
                {
                    if (!PrintWindow(handle, hdc, PwRenderFullContent))
                    {
                        return false;
                    }
                }
                finally
                {
                    graphics.ReleaseHdc(hdc);
                }
            }

            return Save(bitmap, path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryGetWindowRect(Window window, out Rect rect)
    {
        rect = default;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out rect))
        {
            return false;
        }

        return rect.Width > 0 && rect.Height > 0;
    }

    private static bool Save(Bitmap bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bitmap.Save(path, ImageFormat.Png);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;

        public int Height => Bottom - Top;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint flags);
}
