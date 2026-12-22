using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MultiScreenRecorder.Services;

internal static class DxgiOutputHelper
{
    public static int? FindOutputIndex(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return null;

        try
        {
            var iidFactory = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387"); // IDXGIFactory1
            if (CreateDXGIFactory1(ref iidFactory, out var factoryObj) != 0 || factoryObj == null)
                return null;

            var factory = (IDXGIFactory1)factoryObj;
            try
            {
                // ddagrab defaults to adapter 0 and enumerates outputs in DXGI order.
                for (uint adapterIdx = 0; factory.EnumAdapters1(adapterIdx, out var adapterObj) == 0; adapterIdx++)
                {
                    var adapter = (IDXGIAdapter1)adapterObj;
                    try
                    {
                        for (uint outIdx = 0; adapter.EnumOutputs(outIdx, out var outputObj) == 0; outIdx++)
                        {
                            var output = (IDXGIOutput)outputObj;
                            try
                            {
                                if (output.GetDesc(out var desc) == 0 &&
                                    string.Equals(desc.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    Debug.WriteLine($"DXGI map: {deviceName} -> adapter={adapterIdx}, output_idx={outIdx}");
                                    return (int)outIdx;
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(output);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(adapter);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"DxgiOutputHelper failed: {ex.Message}");
        }

        return null;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppFactory);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [ComImport, Guid("770AAE78-F26F-4DBA-A829-253C83D1B387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        // IDXGIObject
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr pData);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr pUnknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint pDataSize, IntPtr pData);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr ppParent);
        // IDXGIFactory
        [PreserveSig] int EnumAdapters(uint adapter, out IntPtr ppAdapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr windowHandle, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr pWindowHandle);
        [PreserveSig] int CreateSwapChain(IntPtr pDevice, IntPtr pDesc, out IntPtr ppSwapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr ppAdapter);
        // IDXGIFactory1
        [PreserveSig] int EnumAdapters1(uint adapter, [MarshalAs(UnmanagedType.IUnknown)] out object ppAdapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038F61-3839-4626-91FD-086879011A05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        // IDXGIObject
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr pData);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr pUnknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint pDataSize, IntPtr pData);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr ppParent);
        // IDXGIAdapter
        [PreserveSig] int EnumOutputs(uint output, [MarshalAs(UnmanagedType.IUnknown)] out object ppOutput);
        [PreserveSig] int GetDesc(IntPtr pDesc);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long pUMDVersion);
        // IDXGIAdapter1
        [PreserveSig] int GetDesc1(IntPtr pDesc);
    }

    [ComImport, Guid("AE02EEDB-C735-4690-8D52-5A8DC20213AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput
    {
        // IDXGIObject
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr pData);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr pUnknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint pDataSize, IntPtr pData);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr ppParent);
        // IDXGIOutput
        [PreserveSig] int GetDesc(out DXGI_OUTPUT_DESC pDesc);
    }
}
