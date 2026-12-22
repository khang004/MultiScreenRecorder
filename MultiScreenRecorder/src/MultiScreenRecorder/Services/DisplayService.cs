using System.Runtime.InteropServices;
using System.Windows.Forms;
using MultiScreenRecorder.Models;

namespace MultiScreenRecorder.Services;

public sealed class DisplayService
{
    private const int EnumCurrentSettings = -1;

    public IReadOnlyList<DisplayInfo> GetDisplays() =>
        Screen.AllScreens.Select((s, i) => new DisplayInfo
        {
            Index = i + 1,
            DeviceName = s.DeviceName,
            X = s.Bounds.X,
            Y = s.Bounds.Y,
            Width = s.Bounds.Width,
            Height = s.Bounds.Height,
            RefreshRate = GetRefreshRate(s.DeviceName),
            Primary = s.Primary
        }).ToList();

    private static int GetRefreshRate(string deviceName)
    {
        try
        {
            var devMode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(deviceName, EnumCurrentSettings, ref devMode) && devMode.dmDisplayFrequency > 1)
                return devMode.dmDisplayFrequency;
        }
        catch { }
        return 60;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}
