namespace PhoneCam.VirtualCamera;

public enum VirtualCameraLifecycleState
{
    Idle,
    Registering,
    Running,
    Stopped,
    Failed,
}

public enum VirtualCameraPlaceholderState
{
    WaitingForPhone,
    Disconnected,
    SwitchingCamera,
    Overheated,
    PermissionRequired,
}
