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

    public int Create(string friendlyName, out IntPtr handle)
    {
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

    public int PushFrame(IntPtr handle, byte[] nv12, uint width, uint height, uint stride, long timestampUs) =>
        PushFrameResult;

    public int SetPlaceholderState(IntPtr handle, VirtualCameraPlaceholderState state)
    {
        LastPlaceholderState = state;
        return SetPlaceholderStateResult;
    }
}
