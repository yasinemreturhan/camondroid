namespace PhoneCam.VirtualCamera;

/// <summary>
/// Owns the virtual camera's lifecycle and is the only class PhoneCam.App talks to.
/// EnsureStartedAsync must be awaited from a background thread (Task.Run), never from
/// the UI/Dispatcher thread: MFCreateVirtualCamera can deadlock on the UI thread while
/// showing the camera-privacy consent prompt (documented Microsoft Learn warning).
///
/// Every call into INativeVirtualCamera is caught broadly: until the user's first
/// successful Windows build, PhoneCam.VirtualCamera.Native.dll does not exist yet, and
/// even afterward this is a new, less-proven subsystem. A problem here must degrade to
/// "no virtual camera this session," never take down the live video preview with it.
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

            try
            {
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
            catch (Exception exception)
            {
                State = VirtualCameraLifecycleState.Failed;
                LastError = $"Sanal kamera modülü yüklenemedi ({exception.GetType().Name}).";
                return false;
            }
        }
    });

    public void PushFrame(byte[] bgra, int width, int height, long timestampUs)
    {
        lock (_gate)
        {
            if (State != VirtualCameraLifecycleState.Running) return;
        }

        try
        {
            var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);
            _native.PushFrame(_handle, nv12, (uint)width, (uint)height, (uint)width, timestampUs);
        }
        catch (Exception exception)
        {
            LastError = $"Sanal kameraya kare gönderilemedi ({exception.GetType().Name}).";
        }
    }

    public void SetPlaceholderState(VirtualCameraPlaceholderState state)
    {
        lock (_gate)
        {
            if (State != VirtualCameraLifecycleState.Running) return;
        }

        try
        {
            _native.SetPlaceholderState(_handle, state);
        }
        catch (Exception exception)
        {
            LastError = $"Sanal kamera durumu güncellenemedi ({exception.GetType().Name}).";
        }
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            if (State is VirtualCameraLifecycleState.Stopped or VirtualCameraLifecycleState.Idle) return;
            try
            {
                _native.Shutdown(_handle);
            }
            catch (Exception)
            {
                // Best-effort: the process is going away regardless.
            }
            State = VirtualCameraLifecycleState.Stopped;
        }
    }
}
