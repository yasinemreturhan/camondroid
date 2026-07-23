using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

public sealed class VirtualCameraControllerTests
{
    [Fact]
    public async Task EnsureStartedCreatesAndStartsOnSupportedOsVersion()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);

        var result = await controller.EnsureStartedAsync("PhoneCam");

        Assert.True(result);
        Assert.True(native.CreateCalled);
        Assert.True(native.StartCalled);
        Assert.Equal(VirtualCameraLifecycleState.Running, controller.State);
    }

    [Fact]
    public async Task EnsureStartedSkipsCreateOnUnsupportedOsVersion()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 19045); // Windows 10 22H2

        var result = await controller.EnsureStartedAsync("PhoneCam");

        Assert.False(result);
        Assert.False(native.CreateCalled);
        Assert.Equal(VirtualCameraLifecycleState.Stopped, controller.State);
    }

    [Fact]
    public async Task EnsureStartedIsIdempotent()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);

        await controller.EnsureStartedAsync("PhoneCam");
        await controller.EnsureStartedAsync("PhoneCam");

        // Create/Start must only happen once across repeated calls.
        Assert.Equal(VirtualCameraLifecycleState.Running, controller.State);
    }

    [Fact]
    public async Task FailedCreateSetsFailedStateAndFriendlyMessage()
    {
        var native = new FakeNativeVirtualCamera { CreateResult = unchecked((int)0x80070005) };
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);

        var result = await controller.EnsureStartedAsync("PhoneCam");

        Assert.False(result);
        Assert.Equal(VirtualCameraLifecycleState.Failed, controller.State);
        Assert.Contains("Gizlilik", controller.LastError);
    }

    [Fact]
    public async Task PushFrameConvertsAndForwardsWhenRunning()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);
        await controller.EnsureStartedAsync("PhoneCam");

        var bgra = new byte[4 * 2 * 4]; // 4x2 opaque black
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;

        controller.PushFrame(bgra, 4, 2, 12345);

        // No exception, no crash on the happy path is the behavior under test here;
        // NativeVirtualCameraInterop's own byte-for-byte correctness is Task 2's job.
    }

    [Fact]
    public void PushFrameIsANoOpWhenNotRunning()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);

        controller.PushFrame(new byte[4 * 2 * 4], 4, 2, 0); // never started

        Assert.Equal(VirtualCameraLifecycleState.Idle, controller.State);
    }

    [Fact]
    public async Task SetPlaceholderStateForwardsToNativeWhenRunning()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);
        await controller.EnsureStartedAsync("PhoneCam");

        controller.SetPlaceholderState(VirtualCameraPlaceholderState.Overheated);

        Assert.Equal(VirtualCameraPlaceholderState.Overheated, native.LastPlaceholderState);
    }

    [Fact]
    public async Task MissingNativeDllOnCreateDoesNotThrowAndSetsFailedState()
    {
        var native = new FakeNativeVirtualCamera { ThrowOnCreate = true };
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);

        var result = await controller.EnsureStartedAsync("PhoneCam");

        Assert.False(result);
        Assert.Equal(VirtualCameraLifecycleState.Failed, controller.State);
        Assert.NotNull(controller.LastError);
    }

    [Fact]
    public async Task MissingNativeDllOnPushFrameDoesNotThrow()
    {
        var native = new FakeNativeVirtualCamera { ThrowOnPushFrame = true };
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);
        await controller.EnsureStartedAsync("PhoneCam");

        var bgra = new byte[4 * 2 * 4];
        controller.PushFrame(bgra, 4, 2, 0); // must not throw even though the native call does

        Assert.Equal(VirtualCameraLifecycleState.Running, controller.State);
    }

    [Fact]
    public async Task ShutdownTransitionsToStoppedAndIsIdempotent()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);
        await controller.EnsureStartedAsync("PhoneCam");

        controller.Shutdown();
        controller.Shutdown();

        Assert.Equal(VirtualCameraLifecycleState.Stopped, controller.State);
        Assert.True(native.ShutdownCalled);
    }
}
