using CheatSheet.Core.Models;

namespace CheatSheet.App.Platform;

public sealed record CursorMovedEventArgs(ScreenPoint CursorPosition, ScreenBounds MonitorWorkArea);
