using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

/// <summary>In-memory INativeVirtualCamera double: records calls, returns configurable HRESULTs.</summary>
public sealed class FakeNativeVirtualCamera : INativeVirtualCamera
{
    public int CreateResult { get; set; }
    public int StartResult { get; set; }
    public int StopResult { get; set; }
    public int ShutdownResult { get; set; }
    public int PushFrameResult { get; set; }
    public int SetPlaceholderStateResult { get; set; }

    public bool CreateCalled { get; private set; }
    public bool StartCalled { get; private set; }
    public bool StopCalled { get; private set; }
    public bool ShutdownCalled { get; private set; }
    public VirtualCameraPlaceholderState? LastPlaceholderState { get; private set; }

    /// <summary>Simulates the native DLL not being deployed yet (DllNotFoundException etc.).</summary>
    public bool ThrowOnCreate { get; set; }
    public bool ThrowOnPushFrame { get; set; }

    public int Create(string friendlyName, out IntPtr handle)
    {
        if (ThrowOnCreate) throw new DllNotFoundException("PhoneCam.VirtualCamera.Native.dll");
        CreateCalled = true;
        handle = new IntPtr(1);
        return CreateResult;
    }

    public int Start(IntPtr handle)
    {
        StartCalled = true;
        return StartResult;
    }

    public int Stop(IntPtr handle)
    {
        StopCalled = true;
        return StopResult;
    }

    public int Shutdown(IntPtr handle)
    {
        ShutdownCalled = true;
        return ShutdownResult;
    }

    public int PushFrame(IntPtr handle, byte[] nv12, uint width, uint height, uint stride, long timestampUs)
    {
        if (ThrowOnPushFrame) throw new DllNotFoundException("PhoneCam.VirtualCamera.Native.dll");
        return PushFrameResult;
    }

    public int SetPlaceholderState(IntPtr handle, VirtualCameraPlaceholderState state)
    {
        LastPlaceholderState = state;
        return SetPlaceholderStateResult;
    }
}
