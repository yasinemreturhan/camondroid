namespace PhoneCam.VirtualCamera;

public interface IVirtualCameraFrameSink
{
    void PushFrame(byte[] bgra, int width, int height, long timestampUs);
    void SetPlaceholderState(VirtualCameraPlaceholderState state);
}
