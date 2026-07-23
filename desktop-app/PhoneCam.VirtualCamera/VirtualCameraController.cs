namespace PhoneCam.VirtualCamera;

/// <summary>
/// Owns the virtual camera's lifecycle and is the only class PhoneCam.App talks to.
/// EnsureStartedAsync must be awaited from a background thread (Task.Run), never from
/// the UI/Dispatcher thread: MFCreateVirtualCamera can deadlock on the UI thread while
/// showing the camera-privacy consent prompt (documented Microsoft Learn warning).
/// </summary>
public sealed class VirtualCameraController : IVirtualCameraFrameSink
{
    private const int MinimumSupportedBuild = 22000;

    private readonly INativeVirtualCamera _native;
    private readonly int _osBuildNumber;
    private readonly object _gate = new();
    private IntPtr _handle;

    public VirtualCameraController(INativeVirtualCamera native, int osBuildNumber)
    {
        _native = native;
        _osBuildNumber = osBuildNumber;
    }

    public VirtualCameraLifecycleState State { get; private set; } = VirtualCameraLifecycleState.Idle;
    public string? LastError { get; private set; }

    public Task<bool> EnsureStartedAsync(string friendlyName) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (State is VirtualCameraLifecycleState.Running) return true;
            if (_osBuildNumber < MinimumSupportedBuild)
            {
                State = VirtualCameraLifecycleState.Stopped;
                return false;
            }

            State = VirtualCameraLifecycleState.Registering;

            var createHr = _native.Create(friendlyName, out _handle);
            if (createHr != 0)
            {
                State = VirtualCameraLifecycleState.Failed;
                LastError = VirtualCameraErrorMapper.ToFriendlyMessage(createHr);
                return false;
            }

            var startHr = _native.Start(_handle);
            if (startHr != 0)
            {
                State = VirtualCameraLifecycleState.Failed;
                LastError = VirtualCameraErrorMapper.ToFriendlyMessage(startHr);
                return false;
            }

            State = VirtualCameraLifecycleState.Running;
            return true;
        }
    });

    public void PushFrame(byte[] bgra, int width, int height, long timestampUs)
    {
        lock (_gate)
        {
            if (State != VirtualCameraLifecycleState.Running) return;
        }

        var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);
        _native.PushFrame(_handle, nv12, (uint)width, (uint)height, (uint)width, timestampUs);
    }

    public void SetPlaceholderState(VirtualCameraPlaceholderState state)
    {
        lock (_gate)
        {
            if (State != VirtualCameraLifecycleState.Running) return;
        }

        _native.SetPlaceholderState(_handle, state);
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            if (State is VirtualCameraLifecycleState.Stopped or VirtualCameraLifecycleState.Idle) return;
            _native.Shutdown(_handle);
            State = VirtualCameraLifecycleState.Stopped;
        }
    }
}
