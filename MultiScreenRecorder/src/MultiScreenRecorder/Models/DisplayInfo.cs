namespace MultiScreenRecorder.Models;

public sealed class DisplayInfo
{
    public int Index { get; init; }
    public string DeviceName { get; init; } = "";
    public string FriendlyName => $"Màn hình {Index}";
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int RefreshRate { get; init; }
    public bool Primary { get; init; }
    public int RecommendedFps => RefreshRate >= 55 ? 60 : 30;
    public string Resolution => RefreshRate > 0 ? $"{Width} × {Height} · {RefreshRate} Hz" : $"{Width} × {Height}";
    public string Position => $"X: {X}, Y: {Y}";
}
