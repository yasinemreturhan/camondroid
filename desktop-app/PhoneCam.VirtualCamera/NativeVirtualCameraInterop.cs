using System.Runtime.InteropServices;

namespace PhoneCam.VirtualCamera;

/// <summary>
/// Thin P/Invoke wrapper over PhoneCam.VirtualCamera.Native.dll's C ABI. Every method
/// returns a raw HRESULT (0 = S_OK); VirtualCameraErrorMapper turns failures into
/// user-facing messages. Not unit-tested: it calls into a native DLL that only
/// exists on Windows. INativeVirtualCamera exists so the caller-facing logic is.
/// </summary>
public sealed class NativeVirtualCameraInterop : INativeVirtualCamera
{
    private const string DllName = "PhoneCam.VirtualCamera.Native.dll";

    [DllImport(DllName, CharSet = CharSet.Unicode)]
    private static extern int PhoneCamVCam_Create(string friendlyName, out IntPtr handleOut);

    [DllImport(DllName)]
    private static extern int PhoneCamVCam_Start(IntPtr handle);

    [DllImport(DllName)]
    private static extern int PhoneCamVCam_Stop(IntPtr handle);

    [DllImport(DllName)]
    private static extern int PhoneCamVCam_Shutdown(IntPtr handle);

    [DllImport(DllName)]
    private static extern int PhoneCamVCam_PushFrame(
        IntPtr handle, byte[] nv12, uint width, uint height, uint stride, long timestampUs);

    [DllImport(DllName)]
    private static extern int PhoneCamVCam_SetPlaceholderState(IntPtr handle, int placeholderState);

    public int Create(string friendlyName, out IntPtr handle) => PhoneCamVCam_Create(friendlyName, out handle);
    public int Start(IntPtr handle) => PhoneCamVCam_Start(handle);
    public int Stop(IntPtr handle) => PhoneCamVCam_Stop(handle);
    public int Shutdown(IntPtr handle) => PhoneCamVCam_Shutdown(handle);

    public int PushFrame(IntPtr handle, byte[] nv12, uint width, uint height, uint stride, long timestampUs) =>
        PhoneCamVCam_PushFrame(handle, nv12, width, height, stride, timestampUs);

    public int SetPlaceholderState(IntPtr handle, VirtualCameraPlaceholderState state) =>
        PhoneCamVCam_SetPlaceholderState(handle, (int)state);
}
