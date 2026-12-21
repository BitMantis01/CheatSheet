using System.IO;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingCopyPixelOperation = System.Drawing.CopyPixelOperation;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;
using DrawingSize = System.Drawing.Size;

namespace CheatSheet.App.Platform;

public sealed class DpiScreenCapturer : IScreenCapturer
{
    public DpiScreenCapturer()
    {
    }

    public byte[] CaptureRegionAsPng(ScreenRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);

        if (region.IsEmpty)
        {
            throw new ArgumentException("Capture region must have positive width and height.", nameof(region));
        }

        using var bitmap = new DrawingBitmap(region.Width, region.Height, DrawingPixelFormat.Format32bppArgb);
        using (DrawingGraphics graphics = DrawingGraphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                region.X,
                region.Y,
                0,
                0,
                new DrawingSize(region.Width, region.Height),
                DrawingCopyPixelOperation.SourceCopy);
        }

        using var memoryStream = new MemoryStream();
        bitmap.Save(memoryStream, DrawingImageFormat.Png);
        return memoryStream.ToArray();
    }
}
