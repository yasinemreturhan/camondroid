namespace PhoneCam.VirtualCamera;

public interface INativeVirtualCamera
{
    int Create(string friendlyName, out IntPtr handle);
    int Start(IntPtr handle);
    int Stop(IntPtr handle);
    int Shutdown(IntPtr handle);
    int PushFrame(IntPtr handle, byte[] nv12, uint width, uint height, uint stride, long timestampUs);
    int SetPlaceholderState(IntPtr handle, VirtualCameraPlaceholderState state);
}
