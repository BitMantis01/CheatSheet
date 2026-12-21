using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IScreenCapturer
{
    byte[] CaptureRegionAsPng(ScreenRegion region);
}
