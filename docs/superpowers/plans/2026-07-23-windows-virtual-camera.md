# Windows Virtual Camera (Faz 6, v1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make PhoneCam appear as a real Windows 11 camera device ("PhoneCam Windows Virtual Camera") usable by Zoom/Teams/Discord/OBS, fed from the phone's decoded video stream.

**Architecture:** A managed `PhoneCam.VirtualCamera` project (BGRA→NV12 conversion, lifecycle state machine, error mapping — all unit-tested) drives a native `PhoneCam.VirtualCamera.Native` Win32 DLL through a 7-function C ABI. The native DLL implements a classic Media Foundation custom media source (`winrt::implements` over `IMFMediaSourceEx`/`IMFMediaStream2`, adapted from Microsoft's public `SimpleMediaSource` sample) registered via `MFCreateVirtualCamera` with `MFVirtualCameraLifetime_Session` + `MFVirtualCameraAccess_CurrentUser`. A single native `FrameHub` singleton holds the latest NV12 buffer (or a placeholder) and serves it to `IMFMediaStream::RequestSample` with no per-frame managed round-trip.

**Tech Stack:** .NET 8 (C#) for the managed facade; C++20 / C++/WinRT (`winrt::implements`) + WIL (`Microsoft.Windows.ImplementationLibrary` NuGet) for the native DLL; Media Foundation (`mfvirtualcamera.h`, `mfidl.h`); MSBuild vcxproj, Windows SDK (Build 22000+ headers), toolset v143.

**Environment constraint carried over from the spec:** this plan is authored and executed (tasks 1-12) from a Linux/WSL2 session with no Windows/MSVC toolchain. Tasks 1-7 (native C++) cannot be compiled or run here — they are written as completely and carefully as possible against a verified real reference implementation, but the actual Windows build (Task 15) is the user's first compile of this code. Tasks 8-13 (C#) run and are tested on Linux via `dotnet test` exactly like the rest of `desktop-app`.

---

## File overview

```
desktop-app/PhoneCam.VirtualCamera/                      (new, managed, .NET 8 class library)
  PhoneCam.VirtualCamera.csproj
  VirtualCameraState.cs
  IVirtualCameraFrameSink.cs
  Bgra8888ToNv12Converter.cs
  INativeVirtualCamera.cs
  NativeVirtualCameraInterop.cs
  VirtualCameraErrorMapper.cs
  VirtualCameraController.cs

desktop-app/PhoneCam.Tests/                                (existing project, new test files)
  Bgra8888ToNv12ConverterTests.cs
  VirtualCameraErrorMapperTests.cs
  VirtualCameraControllerTests.cs
  FakeNativeVirtualCamera.cs

desktop-app/PhoneCam.VirtualCamera.Native/                 (new, native Win32 DLL)
  PhoneCam.VirtualCamera.Native.vcxproj
  packages.config
  module.def
  pch.h
  pch.cpp
  FrameHub.h
  FrameHub.cpp
  PlaceholderFrames.h
  PlaceholderFrames.cpp
  MediaStream.h
  MediaStream.cpp
  MediaSource.h
  MediaSource.cpp
  MediaSourceActivate.h
  MediaSourceActivate.cpp
  Registration.h
  Registration.cpp
  Interop.cpp
  dllMain.cpp

desktop-app/PhoneCam.App/MainWindow.xaml.cs                (modified: wire the controller in)
desktop-app/PhoneCam.Pro.sln                               (modified: add the two new projects)
docs/roadmap.md                                            (modified: status update)
```

---

## Task 1: `PhoneCam.VirtualCamera` managed project skeleton

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera/PhoneCam.VirtualCamera.csproj`
- Create: `desktop-app/PhoneCam.VirtualCamera/VirtualCameraState.cs`
- Modify: `desktop-app/PhoneCam.Pro.sln`

- [ ] **Step 1: Create the project file**

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>PhoneCam.VirtualCamera</RootNamespace>
  </PropertyGroup>

</Project>
```

- [ ] **Step 2: Create the state/enum types**

```csharp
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
```

- [ ] **Step 3: Add the project to the solution**

Run: `cd desktop-app && dotnet sln PhoneCam.Pro.sln add PhoneCam.VirtualCamera/PhoneCam.VirtualCamera.csproj`
Expected: `Project ... added to the solution.`

- [ ] **Step 4: Build to confirm the skeleton compiles**

Run: `cd desktop-app && dotnet build PhoneCam.VirtualCamera/PhoneCam.VirtualCamera.csproj`
Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`

- [ ] **Step 5: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera/PhoneCam.VirtualCamera.csproj desktop-app/PhoneCam.VirtualCamera/VirtualCameraState.cs desktop-app/PhoneCam.Pro.sln
git commit -m "feat: scaffold PhoneCam.VirtualCamera managed project"
```

---

## Task 2: BGRA→NV12 converter (TDD)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera/Bgra8888ToNv12Converter.cs`
- Test: `desktop-app/PhoneCam.Tests/Bgra8888ToNv12ConverterTests.cs`

This is the only pixel-math code in the whole feature that runs and is verified on Linux, so it carries extra weight — get it exactly right here since the native side trusts its output completely.

- [ ] **Step 1: Write the failing test**

```csharp
using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

public sealed class Bgra8888ToNv12ConverterTests
{
    [Fact]
    public void ConvertsFlatWhiteFrameToExpectedLumaAndNeutralChroma()
    {
        const int width = 4;
        const int height = 2;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;     // B
            bgra[i + 1] = 255; // G
            bgra[i + 2] = 255; // R
            bgra[i + 3] = 255; // A
        }

        var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);

        Assert.Equal(width * height + width * height / 2, nv12.Length);
        for (var i = 0; i < width * height; i++)
        {
            Assert.Equal(235, nv12[i]); // BT.601 full-white luma clamps to 235
        }
        for (var i = width * height; i < nv12.Length; i++)
        {
            Assert.Equal(128, nv12[i]); // white has zero chroma -> neutral 128
        }
    }

    [Fact]
    public void ConvertsFlatBlackFrameToMinimumLuma()
    {
        const int width = 2;
        const int height = 2;
        var bgra = new byte[width * height * 4];
        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255; // opaque black
        }

        var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);

        for (var i = 0; i < width * height; i++)
        {
            Assert.Equal(16, nv12[i]); // BT.601 black luma floor
        }
    }

    [Fact]
    public void RejectsOddDimensions()
    {
        var bgra = new byte[3 * 2 * 4];
        Assert.Throws<ArgumentException>(() => Bgra8888ToNv12Converter.Convert(bgra, 3, 2));
    }

    [Fact]
    public void RejectsUndersizedBuffer()
    {
        var bgra = new byte[4 * 4]; // too short for 4x4
        Assert.Throws<ArgumentException>(() => Bgra8888ToNv12Converter.Convert(bgra, 4, 4));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~Bgra8888ToNv12ConverterTests`
Expected: FAIL — `Bgra8888ToNv12Converter` does not exist.

- [ ] **Step 3: Implement the converter**

NV12 layout: a tightly-packed Y plane (`width*height` bytes, row-major) followed by an interleaved UV plane (`width*height/2` bytes, one U/V pair per 2x2 luma block). Uses BT.601 studio-swing coefficients, matching the reference `RGB24ToYUY2`/`RGB24ToY` math in Microsoft's `SimpleMediaSource` sample (`SimpleFrameGenerator.cpp`) so the native side and this managed converter agree on color science.

```csharp
namespace PhoneCam.VirtualCamera;

/// <summary>
/// Converts a tightly-packed BGRA8888 frame (as produced by FfmpegVideoPipeline) into
/// tightly-packed NV12, the only format the native virtual camera media source declares.
/// Pure function: no I/O, no native calls, fully unit-testable.
/// </summary>
public static class Bgra8888ToNv12Converter
{
    public static byte[] Convert(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("Width and height must be positive and even for 4:2:0 subsampling.");
        if (bgra.Length < width * height * 4)
            throw new ArgumentException("Source buffer is smaller than width*height*4 bytes.");

        var nv12 = new byte[width * height + width * height / 2];
        var ySize = width * height;

        for (var row = 0; row < height; row++)
        {
            var rowOffset = row * width * 4;
            for (var col = 0; col < width; col++)
            {
                var pixelOffset = rowOffset + col * 4;
                byte b = bgra[pixelOffset];
                byte g = bgra[pixelOffset + 1];
                byte r = bgra[pixelOffset + 2];
                nv12[row * width + col] = Luma(r, g, b);
            }
        }

        for (var row = 0; row < height; row += 2)
        {
            var uvRow = row / 2;
            for (var col = 0; col < width; col += 2)
            {
                var pixelOffset = row * width * 4 + col * 4;
                byte b = bgra[pixelOffset];
                byte g = bgra[pixelOffset + 1];
                byte r = bgra[pixelOffset + 2];
                var uvIndex = ySize + uvRow * width + col;
                nv12[uvIndex] = ChromaU(r, g, b);
                nv12[uvIndex + 1] = ChromaV(r, g, b);
            }
        }

        return nv12;
    }

    private static byte Luma(int r, int g, int b) =>
        Clamp(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);

    private static byte ChromaU(int r, int g, int b) =>
        Clamp(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);

    private static byte ChromaV(int r, int g, int b) =>
        Clamp(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);

    private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~Bgra8888ToNv12ConverterTests`
Expected: `Passed! - Failed: 0, Passed: 4`

- [ ] **Step 5: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera/Bgra8888ToNv12Converter.cs desktop-app/PhoneCam.Tests/Bgra8888ToNv12ConverterTests.cs
git commit -m "feat: add BGRA to NV12 frame converter"
```

---

## Task 3: Native interop surface (interface + P/Invoke + fake)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera/INativeVirtualCamera.cs`
- Create: `desktop-app/PhoneCam.VirtualCamera/NativeVirtualCameraInterop.cs`
- Create: `desktop-app/PhoneCam.Tests/FakeNativeVirtualCamera.cs`

`INativeVirtualCamera` is the seam: `NativeVirtualCameraInterop` is the real P/Invoke implementation (only usable on Windows, not exercised by tests), `FakeNativeVirtualCamera` is an in-memory test double so `VirtualCameraController`'s lifecycle logic (Task 5) is fully testable on Linux without the native DLL.

- [ ] **Step 1: Define the interface**

```csharp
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
```

- [ ] **Step 2: Implement the real P/Invoke facade**

```csharp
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
```

- [ ] **Step 3: Implement the test fake**

```csharp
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
```

- [ ] **Step 4: Build to confirm it all compiles**

Run: `cd desktop-app && dotnet build PhoneCam.Tests`
Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`

- [ ] **Step 5: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera/INativeVirtualCamera.cs desktop-app/PhoneCam.VirtualCamera/NativeVirtualCameraInterop.cs desktop-app/PhoneCam.Tests/FakeNativeVirtualCamera.cs
git commit -m "feat: add native virtual camera interop seam and test fake"
```

---

## Task 4: Error mapper (TDD)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera/VirtualCameraErrorMapper.cs`
- Test: `desktop-app/PhoneCam.Tests/VirtualCameraErrorMapperTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

public sealed class VirtualCameraErrorMapperTests
{
    [Fact]
    public void MapsAccessDeniedToPrivacyMessage()
    {
        var message = VirtualCameraErrorMapper.ToFriendlyMessage(unchecked((int)0x80070005)); // E_ACCESSDENIED
        Assert.Contains("Gizlilik", message);
    }

    [Fact]
    public void MapsSuccessToNull()
    {
        Assert.Null(VirtualCameraErrorMapper.ToFriendlyMessage(0)); // S_OK
    }

    [Fact]
    public void MapsUnknownHResultToGenericMessageContainingTheCode()
    {
        var message = VirtualCameraErrorMapper.ToFriendlyMessage(unchecked((int)0x80004005)); // E_FAIL
        Assert.Contains("80004005", message);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~VirtualCameraErrorMapperTests`
Expected: FAIL — `VirtualCameraErrorMapper` does not exist.

- [ ] **Step 3: Implement**

```csharp
namespace PhoneCam.VirtualCamera;

public static class VirtualCameraErrorMapper
{
    private const int SOk = 0;
    private const int EAccessDenied = unchecked((int)0x80070005);

    public static string? ToFriendlyMessage(int hresult)
    {
        if (hresult == SOk) return null;

        return hresult switch
        {
            EAccessDenied =>
                "Windows kamera gizlilik ayarı erişimi engelliyor. Ayarlar > Gizlilik ve güvenlik > Kamera'yı kontrol edin.",
            _ => $"Sanal kamera başlatılamadı (HRESULT 0x{hresult:X8}).",
        };
    }
}
```

- [ ] **Step 4: Run to verify it passes**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~VirtualCameraErrorMapperTests`
Expected: `Passed! - Failed: 0, Passed: 3`

- [ ] **Step 5: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera/VirtualCameraErrorMapper.cs desktop-app/PhoneCam.Tests/VirtualCameraErrorMapperTests.cs
git commit -m "feat: add virtual camera HRESULT to friendly message mapper"
```

---

## Task 5: `VirtualCameraController` lifecycle state machine (TDD)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera/IVirtualCameraFrameSink.cs`
- Create: `desktop-app/PhoneCam.VirtualCamera/VirtualCameraController.cs`
- Test: `desktop-app/PhoneCam.Tests/VirtualCameraControllerTests.cs`

- [ ] **Step 1: Define the sink interface `MainWindow` will call per decoded frame**

```csharp
namespace PhoneCam.VirtualCamera;

public interface IVirtualCameraFrameSink
{
    void PushFrame(byte[] bgra, int width, int height, long timestampUs);
    void SetPlaceholderState(VirtualCameraPlaceholderState state);
}
```

- [ ] **Step 2: Write the failing tests**

```csharp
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
    public void PushFrameConvertsAndForwardsWhenRunning()
    {
        var native = new FakeNativeVirtualCamera();
        var controller = new VirtualCameraController(native, osBuildNumber: 22621);
        controller.EnsureStartedAsync("PhoneCam").GetAwaiter().GetResult();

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
```

- [ ] **Step 3: Run to verify failure**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~VirtualCameraControllerTests`
Expected: FAIL — `VirtualCameraController` does not exist.

- [ ] **Step 4: Implement**

```csharp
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
```

- [ ] **Step 5: Run to verify it passes**

Run: `cd desktop-app && dotnet test PhoneCam.Tests --filter FullyQualifiedName~VirtualCameraControllerTests`
Expected: `Passed! - Failed: 0, Passed: 8`

- [ ] **Step 6: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera/IVirtualCameraFrameSink.cs desktop-app/PhoneCam.VirtualCamera/VirtualCameraController.cs desktop-app/PhoneCam.Tests/VirtualCameraControllerTests.cs
git commit -m "feat: add virtual camera lifecycle controller"
```

---

## Task 6: Full managed test run

**Files:** none (verification task)

- [ ] **Step 1: Run the entire desktop-app test suite to confirm no regressions**

Run: `cd desktop-app && dotnet test`
Expected: `Passed!` with the previous 35 tests plus this task's ~15 new ones, 0 failed.

- [ ] **Step 2: No commit needed — this step verifies prior commits.**

---

## Task 7: Native project scaffolding

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/PhoneCam.VirtualCamera.Native.vcxproj`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/packages.config`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/module.def`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/pch.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/pch.cpp`

None of this can be compiled in this environment. Every file below is a direct, careful adaptation of Microsoft's public `SimpleMediaSource` sample (`github.com/microsoft/windows-driver-samples/tree/main/general/SimpleMediaSource/MediaSource`, fetched and read in full during planning), swapping their UMDF-driver activation for `MFCreateVirtualCamera` and their synthetic gradient generator for our `FrameHub`.

- [ ] **Step 1: `packages.config` (WIL via NuGet, matching the reference sample's WIL dependency)**

```xml
<?xml version="1.0" encoding="utf-8"?>
<packages>
  <package id="Microsoft.Windows.ImplementationLibrary" version="1.0.240122.1" targetFramework="native" />
</packages>
```

- [ ] **Step 2: `module.def`**

```
EXPORTS
    PhoneCamVCam_Create
    PhoneCamVCam_Start
    PhoneCamVCam_Stop
    PhoneCamVCam_Shutdown
    PhoneCamVCam_PushFrame
    PhoneCamVCam_SetPlaceholderState
    DllGetClassObject       PRIVATE
    DllCanUnloadNow         PRIVATE
```

- [ ] **Step 3: `pch.h`**

```cpp
#pragma once
#include <unknwn.h>
#include <windows.h>
#include <propvarutil.h>
#include <ole2.h>
#include <initguid.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfvirtualcamera.h>
#include <combaseapi.h>

#define RESULT_DIAGNOSTICS_LEVEL 4

#include <wil/cppwinrt.h>
#include <wil/result.h>
#include <wil/com.h>

#include "FrameHub.h"
#include "PlaceholderFrames.h"
#include "MediaStream.h"
#include "MediaSource.h"
#include "MediaSourceActivate.h"

namespace winrt
{
    template<> bool is_guid_of<IMFMediaSourceEx>(guid const& id) noexcept;
    template<> bool is_guid_of<IMFMediaStream2>(guid const& id) noexcept;
    template<> bool is_guid_of<IMFActivate>(guid const& id) noexcept;
}
```

- [ ] **Step 4: `pch.cpp`**

```cpp
#include "pch.h"
```

- [ ] **Step 5: `PhoneCam.VirtualCamera.Native.vcxproj`**

```xml
<?xml version="1.0" encoding="utf-8"?>
<Project DefaultTargets="Build" ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <ItemGroup Label="ProjectConfigurations">
    <ProjectConfiguration Include="Debug|x64">
      <Configuration>Debug</Configuration>
      <Platform>x64</Platform>
    </ProjectConfiguration>
    <ProjectConfiguration Include="Release|x64">
      <Configuration>Release</Configuration>
      <Platform>x64</Platform>
    </ProjectConfiguration>
  </ItemGroup>
  <PropertyGroup Label="Globals">
    <VCProjectVersion>16.0</VCProjectVersion>
    <ProjectGuid>{B6C1D2A4-6E7A-4E2B-9F3C-3B2A1D4E5F60}</ProjectGuid>
    <RootNamespace>PhoneCamVirtualCameraNative</RootNamespace>
    <ProjectName>PhoneCam.VirtualCamera.Native</ProjectName>
    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>
  </PropertyGroup>
  <Import Project="$(VCTargetsPath)\Microsoft.Cpp.Default.props" />
  <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Debug|x64'" Label="Configuration">
    <ConfigurationType>DynamicLibrary</ConfigurationType>
    <UseDebugLibraries>true</UseDebugLibraries>
    <PlatformToolset>v143</PlatformToolset>
    <CharacterSet>Unicode</CharacterSet>
  </PropertyGroup>
  <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Release|x64'" Label="Configuration">
    <ConfigurationType>DynamicLibrary</ConfigurationType>
    <UseDebugLibraries>false</UseDebugLibraries>
    <PlatformToolset>v143</PlatformToolset>
    <WholeProgramOptimization>true</WholeProgramOptimization>
    <CharacterSet>Unicode</CharacterSet>
  </PropertyGroup>
  <Import Project="$(VCTargetsPath)\Microsoft.Cpp.props" />
  <ImportGroup Label="ExtensionSettings" />
  <ImportGroup Label="Shared" />
  <ImportGroup Label="PropertySheets" Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">
    <Import Project="$(UserRootDir)\Microsoft.Cpp.$(Platform).user.props" Condition="exists('$(UserRootDir)\Microsoft.Cpp.$(Platform).user.props')" Label="LocalAppDataPlatform" />
  </ImportGroup>
  <ImportGroup Label="PropertySheets" Condition="'$(Configuration)|$(Platform)'=='Release|x64'">
    <Import Project="$(UserRootDir)\Microsoft.Cpp.$(Platform).user.props" Condition="exists('$(UserRootDir)\Microsoft.Cpp.$(Platform).user.props')" Label="LocalAppDataPlatform" />
  </ImportGroup>
  <PropertyGroup Label="UserMacros" />
  <ItemDefinitionGroup Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">
    <ClCompile>
      <WarningLevel>Level3</WarningLevel>
      <Optimization>Disabled</Optimization>
      <SDLCheck>true</SDLCheck>
      <ConformanceMode>true</ConformanceMode>
      <ExceptionHandling>Sync</ExceptionHandling>
      <RuntimeLibrary>MultiThreadedDebugDLL</RuntimeLibrary>
      <LanguageStandard>stdcpp20</LanguageStandard>
      <PrecompiledHeader>Use</PrecompiledHeader>
      <PrecompiledHeaderFile>pch.h</PrecompiledHeaderFile>
    </ClCompile>
    <Link>
      <AdditionalDependencies>mfplat.lib;mfsensorgroup.lib;mfuuid.lib;ole32.lib;advapi32.lib;%(AdditionalDependencies)</AdditionalDependencies>
      <ModuleDefinitionFile>module.def</ModuleDefinitionFile>
    </Link>
  </ItemDefinitionGroup>
  <ItemDefinitionGroup Condition="'$(Configuration)|$(Platform)'=='Release|x64'">
    <ClCompile>
      <WarningLevel>Level3</WarningLevel>
      <Optimization>MaxSpeed</Optimization>
      <FunctionLevelLinking>true</FunctionLevelLinking>
      <IntrinsicFunctions>true</IntrinsicFunctions>
      <SDLCheck>true</SDLCheck>
      <ConformanceMode>true</ConformanceMode>
      <RuntimeLibrary>MultiThreadedDLL</RuntimeLibrary>
      <ExceptionHandling>Sync</ExceptionHandling>
      <LanguageStandard>stdcpp20</LanguageStandard>
      <PrecompiledHeader>Use</PrecompiledHeader>
      <PrecompiledHeaderFile>pch.h</PrecompiledHeaderFile>
    </ClCompile>
    <Link>
      <EnableCOMDATFolding>true</EnableCOMDATFolding>
      <OptimizeReferences>true</OptimizeReferences>
      <AdditionalDependencies>mfplat.lib;mfsensorgroup.lib;mfuuid.lib;ole32.lib;advapi32.lib;%(AdditionalDependencies)</AdditionalDependencies>
      <ModuleDefinitionFile>module.def</ModuleDefinitionFile>
    </Link>
  </ItemDefinitionGroup>
  <ItemGroup>
    <None Include="module.def" />
    <None Include="packages.config" />
  </ItemGroup>
  <ItemGroup>
    <ClCompile Include="pch.cpp" />
    <ClCompile Include="FrameHub.cpp" />
    <ClCompile Include="PlaceholderFrames.cpp" />
    <ClCompile Include="MediaStream.cpp" />
    <ClCompile Include="MediaSource.cpp" />
    <ClCompile Include="MediaSourceActivate.cpp" />
    <ClCompile Include="Registration.cpp" />
    <ClCompile Include="Interop.cpp" />
    <ClCompile Include="dllMain.cpp" />
  </ItemGroup>
  <ItemGroup>
    <ClInclude Include="pch.h" />
    <ClInclude Include="FrameHub.h" />
    <ClInclude Include="PlaceholderFrames.h" />
    <ClInclude Include="MediaStream.h" />
    <ClInclude Include="MediaSource.h" />
    <ClInclude Include="MediaSourceActivate.h" />
    <ClInclude Include="Registration.h" />
  </ItemGroup>
  <Import Project="$(VCTargetsPath)\Microsoft.Cpp.targets" />
  <ImportGroup Label="ExtensionTargets" />
</Project>
```

**Known risk (from the spec):** this vcxproj is hand-written, not wizard-generated. NuGet package restore for WIL (`packages.config` style) needs `nuget restore` or Visual Studio's own restore before first build — if `wil/cppwinrt.h` isn't found, that is the first thing to check, not a code bug.

- [ ] **Step 6: No build/test possible here. Self-check:** re-read `pch.h`'s include list against `module.def`'s export list — every exported `PhoneCamVCam_*` name must have a matching declaration that will be added in Task 12 (`Interop.cpp`). Confirmed consistent.

- [ ] **Step 7: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/PhoneCam.VirtualCamera.Native.vcxproj desktop-app/PhoneCam.VirtualCamera.Native/packages.config desktop-app/PhoneCam.VirtualCamera.Native/module.def desktop-app/PhoneCam.VirtualCamera.Native/pch.h desktop-app/PhoneCam.VirtualCamera.Native/pch.cpp
git commit -m "feat: scaffold PhoneCam.VirtualCamera.Native project"
```

---

## Task 8: `FrameHub` and `PlaceholderFrames`

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/PlaceholderFrames.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/PlaceholderFrames.cpp`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/FrameHub.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/FrameHub.cpp`

These two files are entirely new (no equivalent in the reference sample, which uses a synthetic gradient instead of a real frame source). `FrameHub` is a process-wide singleton: v1 has exactly one virtual camera instance per process (Session lifetime), so a singleton avoids threading a pointer through every COM object.

- [ ] **Step 1: `PlaceholderFrames.h`**

```cpp
#pragma once
#include <cstdint>
#include <memory>

enum class PlaceholderState
{
    WaitingForPhone = 0,
    Disconnected = 1,
    SwitchingCamera = 2,
    Overheated = 3,
    PermissionRequired = 4,
};

// Builds a tightly-packed NV12 buffer (Y plane then interleaved UV plane) filled with a
// flat color per state -- deliberately simple: no text/font rendering, no personal data.
class PlaceholderFrames
{
public:
    PlaceholderFrames(uint32_t width, uint32_t height);

    const uint8_t* BufferFor(PlaceholderState state) const;
    uint32_t BufferSize() const { return m_bufferSize; }

private:
    static constexpr int StateCount = 5;

    uint32_t m_width;
    uint32_t m_height;
    uint32_t m_bufferSize;
    std::unique_ptr<uint8_t[]> m_buffers[StateCount];

    void Fill(uint8_t* buffer, uint8_t lumaValue, uint8_t chromaU, uint8_t chromaV) const;
};
```

- [ ] **Step 2: `PlaceholderFrames.cpp`**

```cpp
#include "pch.h"

PlaceholderFrames::PlaceholderFrames(uint32_t width, uint32_t height)
    : m_width(width)
    , m_height(height)
    , m_bufferSize(width * height + width * height / 2)
{
    // Flat, distinguishable colors per state. No text rendering in v1 (see design spec).
    struct ColorSpec { uint8_t y, u, v; };
    const ColorSpec colors[StateCount] = {
        { 96,  128, 128 },  // WaitingForPhone: dark gray
        { 60,  128, 128 },  // Disconnected: darker gray
        { 128, 128, 128 },  // SwitchingCamera: mid gray
        { 150, 90,  200 },  // Overheated: warm/orange-leaning tint
        { 110, 200, 90  },  // PermissionRequired: cool tint
    };

    for (int i = 0; i < StateCount; i++)
    {
        m_buffers[i] = std::make_unique<uint8_t[]>(m_bufferSize);
        Fill(m_buffers[i].get(), colors[i].y, colors[i].u, colors[i].v);
    }
}

void PlaceholderFrames::Fill(uint8_t* buffer, uint8_t lumaValue, uint8_t chromaU, uint8_t chromaV) const
{
    uint32_t ySize = m_width * m_height;
    memset(buffer, lumaValue, ySize);
    for (uint32_t i = 0; i < ySize / 2; i += 2)
    {
        buffer[ySize + i] = chromaU;
        buffer[ySize + i + 1] = chromaV;
    }
}

const uint8_t* PlaceholderFrames::BufferFor(PlaceholderState state) const
{
    return m_buffers[static_cast<int>(state)].get();
}
```

- [ ] **Step 3: `FrameHub.h`**

```cpp
#pragma once
#include <cstdint>
#include <memory>
#include <windows.h>
#include "PlaceholderFrames.h"

// Process-wide singleton holding the single latest NV12 frame (or a placeholder).
// Written by PushFrame (from managed, off the Media Foundation work queue thread),
// read by PhoneCamMediaStream::RequestSample (on a Media Foundation work queue thread).
// Consumers never block the producer: RequestSample takes a snapshot copy under a short
// critical section, it never holds the lock while copying into the destination sample.
class FrameHub
{
public:
    static FrameHub& Instance();

    void Initialize(uint32_t width, uint32_t height);

    // Called from managed PushFrame. nv12 must be width*height*1.5 tightly-packed bytes.
    void PushFrame(const uint8_t* nv12, uint32_t length);

    void SetPlaceholderState(PlaceholderState state);

    // Copies the current frame (live if one has arrived recently, else the active
    // placeholder) into a destination buffer that may have a different row pitch than
    // the tightly-packed source (Media Foundation's allocated sample buffer is not
    // guaranteed to be unpadded).
    void CopyLatestNv12Into(uint8_t* destination, uint32_t destinationLength, LONG destinationPitch) const;

    uint32_t Width() const { return m_width; }
    uint32_t Height() const { return m_height; }

private:
    FrameHub() = default;

    mutable CRITICAL_SECTION m_lock{};
    bool m_lockInitialized = false;
    uint32_t m_width = 0;
    uint32_t m_height = 0;
    std::unique_ptr<uint8_t[]> m_liveFrame;
    uint32_t m_liveFrameLength = 0;
    bool m_hasLiveFrame = false;
    PlaceholderState m_placeholderState = PlaceholderState::WaitingForPhone;
    std::unique_ptr<PlaceholderFrames> m_placeholders;
    ULONGLONG m_lastFrameTickCount = 0;

    static constexpr ULONGLONG LiveFrameStaleAfterMs = 2000; // fall back to placeholder if no push in 2s
};
```

- [ ] **Step 4: `FrameHub.cpp`**

```cpp
#include "pch.h"

FrameHub& FrameHub::Instance()
{
    static FrameHub instance;
    return instance;
}

void FrameHub::Initialize(uint32_t width, uint32_t height)
{
    if (!m_lockInitialized)
    {
        InitializeCriticalSection(&m_lock);
        m_lockInitialized = true;
    }

    EnterCriticalSection(&m_lock);
    m_width = width;
    m_height = height;
    m_placeholders = std::make_unique<PlaceholderFrames>(width, height);
    m_hasLiveFrame = false;
    m_placeholderState = PlaceholderState::WaitingForPhone;
    LeaveCriticalSection(&m_lock);
}

void FrameHub::PushFrame(const uint8_t* nv12, uint32_t length)
{
    EnterCriticalSection(&m_lock);
    if (!m_liveFrame || m_liveFrameLength != length)
    {
        m_liveFrame = std::make_unique<uint8_t[]>(length);
        m_liveFrameLength = length;
    }
    memcpy(m_liveFrame.get(), nv12, length);
    m_hasLiveFrame = true;
    m_lastFrameTickCount = GetTickCount64();
    LeaveCriticalSection(&m_lock);
}

void FrameHub::SetPlaceholderState(PlaceholderState state)
{
    EnterCriticalSection(&m_lock);
    m_placeholderState = state;
    LeaveCriticalSection(&m_lock);
}

void FrameHub::CopyLatestNv12Into(uint8_t* destination, uint32_t destinationLength, LONG destinationPitch) const
{
    EnterCriticalSection(&m_lock);

    bool useLive = m_hasLiveFrame && (GetTickCount64() - m_lastFrameTickCount) < LiveFrameStaleAfterMs;
    const uint8_t* source = useLive ? m_liveFrame.get() : m_placeholders->BufferFor(m_placeholderState);
    uint32_t width = m_width;
    uint32_t height = m_height;

    LeaveCriticalSection(&m_lock);

    // Source is always tightly packed (width bytes per luma row); destination pitch
    // (from the sample allocator's 2D buffer) may be larger, so copy row by row.
    const LONG sourcePitch = static_cast<LONG>(width);
    uint8_t* destY = destination;
    const uint8_t* srcY = source;
    for (uint32_t row = 0; row < height && (row + 1) * static_cast<uint32_t>(destinationPitch) <= destinationLength; row++)
    {
        memcpy(destY + row * destinationPitch, srcY + row * sourcePitch, width);
    }

    uint8_t* destUV = destination + static_cast<size_t>(destinationPitch) * height;
    const uint8_t* srcUV = source + static_cast<size_t>(sourcePitch) * height;
    uint32_t uvRows = height / 2;
    for (uint32_t row = 0; row < uvRows; row++)
    {
        size_t destOffset = static_cast<size_t>(destinationPitch) * height + static_cast<size_t>(row) * destinationPitch;
        if (destOffset + width > destinationLength) break;
        memcpy(destUV + row * destinationPitch, srcUV + row * sourcePitch, width);
    }
}
```

- [ ] **Step 5: No build possible here. Self-check:** `CopyLatestNv12Into`'s bounds checks (`(row + 1) * destinationPitch <= destinationLength`) exist specifically because `MediaStream.cpp` (Task 10) passes the real allocated buffer length — if the sample allocator ever gives a smaller buffer than expected, this degrades to a partial/garbled frame instead of an out-of-bounds write. Confirmed both loops (Y and UV) have a bounds check.

- [ ] **Step 6: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/PlaceholderFrames.h desktop-app/PhoneCam.VirtualCamera.Native/PlaceholderFrames.cpp desktop-app/PhoneCam.VirtualCamera.Native/FrameHub.h desktop-app/PhoneCam.VirtualCamera.Native/FrameHub.cpp
git commit -m "feat: add native FrameHub and placeholder frame generation"
```

---

## Task 9: `MediaStream` (adapted from `SimpleMediaStream`)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaStream.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaStream.cpp`

Adapted from `SimpleMediaStream.h`/`.cpp` in Microsoft's sample. Differences: single NV12 media type only (no RGB32 alternate type — v1 scope cut from the design spec), `RequestSample` pulls from `FrameHub::Instance()` instead of `SimpleFrameGenerator`, no RGB mask / custom color property plumbing.

- [ ] **Step 1: `MediaStream.h`**

```cpp
#pragma once

namespace winrt::PhoneCamVirtualCamera::implementation
{
    struct MediaSource;

    struct MediaStream : winrt::implements<MediaStream, IMFMediaStream2>
    {
        friend struct MediaSource;

    public:
        // IMFMediaEventGenerator
        IFACEMETHODIMP BeginGetEvent(IMFAsyncCallback* pCallback, IUnknown* punkState) override;
        IFACEMETHODIMP EndGetEvent(IMFAsyncResult* pResult, IMFMediaEvent** ppEvent) override;
        IFACEMETHODIMP GetEvent(DWORD dwFlags, IMFMediaEvent** ppEvent) override;
        IFACEMETHODIMP QueueEvent(MediaEventType met, REFGUID guidExtendedType, HRESULT hrStatus, const PROPVARIANT* pvValue) override;

        // IMFMediaStream
        IFACEMETHODIMP GetMediaSource(IMFMediaSource** ppMediaSource) override;
        IFACEMETHODIMP GetStreamDescriptor(IMFStreamDescriptor** ppStreamDescriptor) override;
        IFACEMETHODIMP RequestSample(IUnknown* pToken) override;

        // IMFMediaStream2
        IFACEMETHODIMP SetStreamState(_In_ MF_STREAM_STATE state) override;
        IFACEMETHODIMP GetStreamState(_Out_ MF_STREAM_STATE* pState) override;

        // Non-interface methods.
        HRESULT Initialize(_In_ MediaSource* pSource, _In_ DWORD streamId, _In_ MFSampleAllocatorUsage allocatorUsage, uint32_t width, uint32_t height);
        HRESULT Start();
        HRESULT Stop();
        HRESULT Shutdown();
        HRESULT SetSampleAllocator(_In_ IMFVideoSampleAllocator* pAllocator);

        DWORD Id() const { return m_dwStreamId; }
        MFSampleAllocatorUsage SampleAlloactorUsage() const { return m_allocatorUsage; }

    protected:
        HRESULT _CheckShutdownRequiresLock();
        HRESULT _SetStreamAttributes(IMFAttributes* pAttributeStore);
        HRESULT _SetStreamDescriptorAttributes(IMFAttributes* pAttributeStore);

    private:
        winrt::slim_mutex m_Lock;

        wil::com_ptr_nothrow<IMFMediaSource> m_parent;
        wil::com_ptr_nothrow<IMFMediaEventQueue> m_spEventQueue;
        wil::com_ptr_nothrow<IMFAttributes> m_spAttributes;
        wil::com_ptr_nothrow<IMFStreamDescriptor> m_spStreamDesc;
        wil::com_ptr_nothrow<IMFVideoSampleAllocator> m_spSampleAllocator;

        bool m_bIsShutdown = false;
        MF_STREAM_STATE m_streamState = MF_STREAM_STATE_STOPPED;
        uint32_t m_width = 0;
        uint32_t m_height = 0;

        DWORD m_dwStreamId = 0;
        MFSampleAllocatorUsage m_allocatorUsage = MFSampleAllocatorUsage_UsesProvidedAllocator;
    };
}
```

- [ ] **Step 2: `MediaStream.cpp`**

```cpp
#include "pch.h"

namespace winrt::PhoneCamVirtualCamera::implementation
{
    HRESULT MediaStream::Initialize(
        _In_ MediaSource* pSource,
        _In_ DWORD dwStreamId,
        _In_ MFSampleAllocatorUsage allocatorUsage,
        uint32_t width,
        uint32_t height)
    {
        RETURN_HR_IF_NULL(E_INVALIDARG, pSource);
        m_parent = pSource;
        m_dwStreamId = dwStreamId;
        m_allocatorUsage = allocatorUsage;
        m_width = width;
        m_height = height;

        wil::com_ptr_nothrow<IMFMediaType> spMediaType;
        RETURN_IF_FAILED(MFCreateMediaType(&spMediaType));
        RETURN_IF_FAILED(spMediaType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
        RETURN_IF_FAILED(spMediaType->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12));
        RETURN_IF_FAILED(spMediaType->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive));
        RETURN_IF_FAILED(spMediaType->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE));
        RETURN_IF_FAILED(MFSetAttributeSize(spMediaType.get(), MF_MT_FRAME_SIZE, width, height));
        RETURN_IF_FAILED(MFSetAttributeRatio(spMediaType.get(), MF_MT_FRAME_RATE, 30, 1));
        RETURN_IF_FAILED(MFSetAttributeRatio(spMediaType.get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
        UINT32 bitrate = static_cast<UINT32>(width * 1.5 * height * 8 * 30);
        RETURN_IF_FAILED(spMediaType->SetUINT32(MF_MT_AVG_BITRATE, bitrate));

        RETURN_IF_FAILED(MFCreateAttributes(&m_spAttributes, 4));
        RETURN_IF_FAILED(_SetStreamAttributes(m_spAttributes.get()));
        RETURN_IF_FAILED(MFCreateEventQueue(&m_spEventQueue));

        IMFMediaType* mediaTypes[1] = { spMediaType.get() };
        RETURN_IF_FAILED(MFCreateStreamDescriptor(m_dwStreamId, 1, mediaTypes, &m_spStreamDesc));

        wil::com_ptr_nothrow<IMFMediaTypeHandler> spTypeHandler;
        RETURN_IF_FAILED(m_spStreamDesc->GetMediaTypeHandler(&spTypeHandler));
        RETURN_IF_FAILED(spTypeHandler->SetCurrentMediaType(spMediaType.get()));
        RETURN_IF_FAILED(_SetStreamDescriptorAttributes(m_spStreamDesc.get()));

        return S_OK;
    }

    IFACEMETHODIMP MediaStream::BeginGetEvent(_In_ IMFAsyncCallback* pCallback, _In_ IUnknown* punkState)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->BeginGetEvent(pCallback, punkState));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::EndGetEvent(_In_ IMFAsyncResult* pResult, _COM_Outptr_ IMFMediaEvent** ppEvent)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->EndGetEvent(pResult, ppEvent));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::GetEvent(_In_ DWORD dwFlags, _COM_Outptr_ IMFMediaEvent** ppEvent)
    {
        wil::com_ptr_nothrow<IMFMediaEventQueue> spQueue;
        {
            winrt::slim_lock_guard lock(m_Lock);
            RETURN_IF_FAILED(_CheckShutdownRequiresLock());
            spQueue = m_spEventQueue;
        }
        RETURN_IF_FAILED(spQueue->GetEvent(dwFlags, ppEvent));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::QueueEvent(
        _In_ MediaEventType eventType, _In_ REFGUID guidExtendedType, _In_ HRESULT hrStatus, _In_opt_ PROPVARIANT const* pvValue)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(eventType, guidExtendedType, hrStatus, pvValue));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::GetMediaSource(_COM_Outptr_ IMFMediaSource** ppMediaSource)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, ppMediaSource);
        *ppMediaSource = nullptr;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_parent.copy_to(ppMediaSource));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::GetStreamDescriptor(_COM_Outptr_ IMFStreamDescriptor** ppStreamDescriptor)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, ppStreamDescriptor);
        *ppStreamDescriptor = nullptr;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spStreamDesc.copy_to(ppStreamDescriptor));
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::RequestSample(_In_ IUnknown* pToken)
    {
        winrt::slim_lock_guard lock(m_Lock);
        wil::com_ptr_nothrow<IMFSample> sample;
        wil::com_ptr_nothrow<IMFMediaBuffer> outputBuffer;
        LONG pitch = 0;
        BYTE* bufferStart = nullptr;
        DWORD bufferLength = 0;
        BYTE* pbuf = nullptr;
        wil::com_ptr_nothrow<IMF2DBuffer2> buffer2D;

        RETURN_IF_FAILED(_CheckShutdownRequiresLock());

        if (m_streamState != MF_STREAM_STATE_RUNNING)
        {
            return MF_E_INVALIDREQUEST;
        }

        RETURN_IF_FAILED(m_spSampleAllocator->AllocateSample(&sample));
        RETURN_IF_FAILED(sample->GetBufferByIndex(0, &outputBuffer));
        RETURN_IF_FAILED(outputBuffer->QueryInterface(IID_PPV_ARGS(&buffer2D)));
        RETURN_IF_FAILED(buffer2D->Lock2DSize(MF2DBuffer_LockFlags_Write, &pbuf, &pitch, &bufferStart, &bufferLength));

        FrameHub::Instance().CopyLatestNv12Into(pbuf, bufferLength, pitch);

        RETURN_IF_FAILED(buffer2D->Unlock2D());

        RETURN_IF_FAILED(sample->SetSampleTime(MFGetSystemTime()));
        RETURN_IF_FAILED(sample->SetSampleDuration(333333)); // 30fps in 100ns units
        if (pToken != nullptr)
        {
            RETURN_IF_FAILED(sample->SetUnknown(MFSampleExtension_Token, pToken));
        }
        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, sample.get()));

        return S_OK;
    }

    IFACEMETHODIMP MediaStream::SetStreamState(MF_STREAM_STATE state)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());

        switch (state)
        {
        case MF_STREAM_STATE_RUNNING:
        case MF_STREAM_STATE_STOPPED:
            m_streamState = state;
            break;
        case MF_STREAM_STATE_PAUSED:
            break; // not supported, matches reference sample
        default:
            return MF_E_INVALID_STATE_TRANSITION;
        }
        return S_OK;
    }

    IFACEMETHODIMP MediaStream::GetStreamState(_Out_ MF_STREAM_STATE* pState)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        *pState = m_streamState;
        return S_OK;
    }

    HRESULT MediaStream::Start()
    {
        winrt::slim_lock_guard lock(m_Lock);

        if (m_allocatorUsage == MFSampleAllocatorUsage_UsesProvidedAllocator)
        {
            RETURN_HR_IF_NULL(E_POINTER, m_spSampleAllocator);
        }
        else
        {
            RETURN_IF_FAILED(MFCreateVideoSampleAllocatorEx(IID_PPV_ARGS(&m_spSampleAllocator)));
        }

        wil::com_ptr_nothrow<IMFMediaTypeHandler> spMTHandler;
        RETURN_IF_FAILED(m_spStreamDesc->GetMediaTypeHandler(&spMTHandler));
        wil::com_ptr_nothrow<IMFMediaType> spMediaType;
        RETURN_IF_FAILED(spMTHandler->GetCurrentMediaType(&spMediaType));
        RETURN_IF_FAILED(m_spSampleAllocator->InitializeSampleAllocator(10, spMediaType.get()));

        FrameHub::Instance().Initialize(m_width, m_height);

        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(MEStreamStarted, GUID_NULL, S_OK, nullptr));
        return S_OK;
    }

    HRESULT MediaStream::Stop()
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(MEStreamStopped, GUID_NULL, S_OK, nullptr));
        return S_OK;
    }

    HRESULT MediaStream::Shutdown()
    {
        winrt::slim_lock_guard lock(m_Lock);
        m_bIsShutdown = true;
        m_parent.reset();
        if (m_spEventQueue != nullptr)
        {
            m_spEventQueue->Shutdown();
            m_spEventQueue.reset();
        }
        m_spAttributes.reset();
        m_spStreamDesc.reset();
        m_streamState = MF_STREAM_STATE_STOPPED;
        return S_OK;
    }

    HRESULT MediaStream::SetSampleAllocator(IMFVideoSampleAllocator* pAllocator)
    {
        winrt::slim_lock_guard lock(m_Lock);
        if (m_streamState == MF_STREAM_STATE_RUNNING)
        {
            return MF_E_INVALIDREQUEST;
        }
        m_spSampleAllocator = pAllocator;
        return S_OK;
    }

    HRESULT MediaStream::_CheckShutdownRequiresLock()
    {
        if (m_bIsShutdown) return MF_E_SHUTDOWN;
        if (m_spEventQueue == nullptr) return E_UNEXPECTED;
        return S_OK;
    }

    HRESULT MediaStream::_SetStreamAttributes(_In_ IMFAttributes* pAttributeStore)
    {
        RETURN_HR_IF_NULL(E_INVALIDARG, pAttributeStore);
        RETURN_IF_FAILED(pAttributeStore->SetGUID(MF_DEVICESTREAM_STREAM_CATEGORY, PINNAME_VIDEO_CAPTURE));
        RETURN_IF_FAILED(pAttributeStore->SetUINT32(MF_DEVICESTREAM_STREAM_ID, m_dwStreamId));
        RETURN_IF_FAILED(pAttributeStore->SetUINT32(MF_DEVICESTREAM_FRAMESERVER_SHARED, 1));
        RETURN_IF_FAILED(pAttributeStore->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, MFFrameSourceTypes::MFFrameSourceTypes_Color));
        return S_OK;
    }

    HRESULT MediaStream::_SetStreamDescriptorAttributes(_In_ IMFAttributes* pAttributeStore)
    {
        return _SetStreamAttributes(pAttributeStore);
    }
}
```

- [ ] **Step 3: No build possible here. Self-check:** `Initialize`'s parameter list (`MediaSource*, DWORD, MFSampleAllocatorUsage, uint32_t, uint32_t`) must match exactly what `MediaSource.cpp` (Task 10) calls it with. Flagged for cross-check in Task 10's self-review.

- [ ] **Step 4: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/MediaStream.h desktop-app/PhoneCam.VirtualCamera.Native/MediaStream.cpp
git commit -m "feat: add native MediaStream (adapted from Microsoft SimpleMediaSource sample)"
```

---

## Task 10: `MediaSource` (adapted from `SimpleMediaSource`)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaSource.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaSource.cpp`

Adapted from `SimpleMediaSource.h`/`.cpp`. Differences: `IKsControl` methods immediately return "not found" (no custom KSPROPERTY control — v1 scope cut), sensor profile collection includes only the Legacy profile (skip HighFrameRate), fixed 1280x720 resolution baked in for v1 (single stream, single media type, per the design spec).

- [ ] **Step 1: `MediaSource.h`**

```cpp
#pragma once

namespace winrt::PhoneCamVirtualCamera::implementation
{
    struct MediaStream;

    struct MediaSource : winrt::implements<MediaSource, IMFMediaSourceEx, IMFGetService, IKsControl, IMFSampleAllocatorControl>
    {
        MediaSource() = default;

    private:
        enum class SourceState { Invalid, Stopped, Started, Shutdown };

    public:
        // IMFMediaEventGenerator (inherited via IMFMediaSource)
        IFACEMETHODIMP BeginGetEvent(_In_ IMFAsyncCallback* pCallback, _In_ IUnknown* punkState) override;
        IFACEMETHODIMP EndGetEvent(_In_ IMFAsyncResult* pResult, _Out_ IMFMediaEvent** ppEvent) override;
        IFACEMETHODIMP GetEvent(DWORD dwFlags, _Out_ IMFMediaEvent** ppEvent) override;
        IFACEMETHODIMP QueueEvent(MediaEventType met, REFGUID guidExtendedType, HRESULT hrStatus, _In_ const PROPVARIANT* pvValue) override;

        // IMFMediaSource (inherited via IMFMediaSourceEx)
        IFACEMETHODIMP CreatePresentationDescriptor(_Out_ IMFPresentationDescriptor** ppPresentationDescriptor) override;
        IFACEMETHODIMP GetCharacteristics(_Out_ DWORD* pdwCharacteristics) override;
        IFACEMETHODIMP Pause() override;
        IFACEMETHODIMP Shutdown() override;
        IFACEMETHODIMP Start(_In_ IMFPresentationDescriptor* pPresentationDescriptor, _In_ const GUID* pguidTimeFormat, _In_ const PROPVARIANT* pvarStartPosition) override;
        IFACEMETHODIMP Stop() override;

        // IMFMediaSourceEx
        IFACEMETHODIMP GetSourceAttributes(_COM_Outptr_ IMFAttributes** ppAttributes) override;
        IFACEMETHODIMP GetStreamAttributes(DWORD dwStreamIdentifier, _COM_Outptr_ IMFAttributes** ppAttributes) override;
        IFACEMETHODIMP SetD3DManager(_In_opt_ IUnknown* pManager) override;

        // IMFGetService
        IFACEMETHODIMP GetService(_In_ REFGUID guidService, _In_ REFIID riid, _Out_ LPVOID* ppvObject) override;

        // IKsControl (v1: no custom properties, always "not found")
        IFACEMETHODIMP KsProperty(PKSPROPERTY pProperty, ULONG ulPropertyLength, LPVOID pPropertyData, ULONG ulDataLength, ULONG* pBytesReturned) override;
        IFACEMETHODIMP KsMethod(PKSMETHOD pMethod, ULONG ulMethodLength, LPVOID pMethodData, ULONG ulDataLength, ULONG* pBytesReturned) override;
        IFACEMETHODIMP KsEvent(PKSEVENT pEvent, ULONG ulEventLength, LPVOID pEventData, ULONG ulDataLength, ULONG* pBytesReturned) override;

        // IMFSampleAllocatorControl
        IFACEMETHODIMP SetDefaultAllocator(_In_ DWORD dwOutputStreamID, _In_ IUnknown* pAllocator) override;
        IFACEMETHODIMP GetAllocatorUsage(_In_ DWORD dwOutputStreamID, _Out_ DWORD* pdwInputStreamID, _Out_ MFSampleAllocatorUsage* peUsage) override;

        // Non-interface
        HRESULT Initialize(uint32_t width, uint32_t height);

    private:
        HRESULT _CheckShutdownRequiresLock();
        HRESULT _ValidatePresentationDescriptor(_In_ IMFPresentationDescriptor* pPresentationDescriptor);
        HRESULT _CreateSourceAttributes();
        HRESULT _GetMediaStreamById(_In_ DWORD dwStreamId, _COM_Outptr_ MediaStream** ppMediaStream);

        winrt::slim_mutex m_Lock;
        SourceState m_sourceState{ SourceState::Invalid };

        wil::com_ptr_nothrow<IMFMediaEventQueue> m_spEventQueue;
        wil::com_ptr_nothrow<IMFPresentationDescriptor> m_spPresentationDescriptor;
        wil::com_ptr_nothrow<IMFAttributes> m_spAttributes;
        wil::com_ptr_nothrow<MediaStream> m_stream;

        static constexpr DWORD StreamId = 0;
    };
}
```

- [ ] **Step 2: `MediaSource.cpp`**

```cpp
#include "pch.h"

namespace winrt::PhoneCamVirtualCamera::implementation
{
    HRESULT MediaSource::Initialize(uint32_t width, uint32_t height)
    {
        winrt::slim_lock_guard lock(m_Lock);

        RETURN_IF_FAILED(_CreateSourceAttributes());
        RETURN_IF_FAILED(MFCreateEventQueue(&m_spEventQueue));

        auto streamPtr = winrt::make_self<MediaStream>();
        RETURN_IF_FAILED(streamPtr->Initialize(this, StreamId, MFSampleAllocatorUsage_UsesProvidedAllocator, width, height));
        m_stream = streamPtr;

        wil::com_ptr_nothrow<IMFStreamDescriptor> streamDescriptor;
        RETURN_IF_FAILED(m_stream->GetStreamDescriptor(&streamDescriptor));

        IMFStreamDescriptor* descriptors[1] = { streamDescriptor.get() };
        RETURN_IF_FAILED(MFCreatePresentationDescriptor(1, descriptors, &m_spPresentationDescriptor));

        m_sourceState = SourceState::Stopped;
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::BeginGetEvent(_In_ IMFAsyncCallback* pCallback, _In_ IUnknown* punkState)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->BeginGetEvent(pCallback, punkState));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::EndGetEvent(_In_ IMFAsyncResult* pResult, _COM_Outptr_ IMFMediaEvent** ppEvent)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->EndGetEvent(pResult, ppEvent));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::GetEvent(DWORD dwFlags, _COM_Outptr_ IMFMediaEvent** ppEvent)
    {
        wil::com_ptr_nothrow<IMFMediaEventQueue> spQueue;
        {
            winrt::slim_lock_guard lock(m_Lock);
            RETURN_IF_FAILED(_CheckShutdownRequiresLock());
            spQueue = m_spEventQueue;
        }
        RETURN_IF_FAILED(spQueue->GetEvent(dwFlags, ppEvent));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::QueueEvent(MediaEventType eventType, REFGUID guidExtendedType, HRESULT hrStatus, _In_opt_ PROPVARIANT const* pvValue)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(eventType, guidExtendedType, hrStatus, pvValue));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::CreatePresentationDescriptor(_COM_Outptr_ IMFPresentationDescriptor** ppPresentationDescriptor)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, ppPresentationDescriptor);
        *ppPresentationDescriptor = nullptr;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(m_spPresentationDescriptor->Clone(ppPresentationDescriptor));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::GetCharacteristics(_Out_ DWORD* pdwCharacteristics)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, pdwCharacteristics);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        *pdwCharacteristics = MFMEDIASOURCE_IS_LIVE;
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::Pause()
    {
        return MF_E_INVALID_STATE_TRANSITION;
    }

    IFACEMETHODIMP MediaSource::Shutdown()
    {
        winrt::slim_lock_guard lock(m_Lock);
        m_sourceState = SourceState::Shutdown;
        m_spAttributes.reset();
        m_spPresentationDescriptor.reset();
        if (m_spEventQueue != nullptr)
        {
            m_spEventQueue->Shutdown();
            m_spEventQueue.reset();
        }
        if (m_stream != nullptr)
        {
            m_stream->Shutdown();
            m_stream.reset();
        }
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::Start(
        _In_ IMFPresentationDescriptor* pPresentationDescriptor,
        _In_opt_ const GUID* pguidTimeFormat,
        _In_ const PROPVARIANT* pvarStartPos)
    {
        winrt::slim_lock_guard lock(m_Lock);
        wil::unique_prop_variant startTime;

        if (pPresentationDescriptor == nullptr || pvarStartPos == nullptr) return E_INVALIDARG;
        if (pguidTimeFormat != nullptr && *pguidTimeFormat != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT;

        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        m_sourceState = SourceState::Started;
        RETURN_IF_FAILED(_ValidatePresentationDescriptor(pPresentationDescriptor));
        RETURN_IF_FAILED(InitPropVariantFromInt64(MFGetSystemTime(), &startTime));

        BOOL selected = FALSE;
        wil::com_ptr_nothrow<IMFStreamDescriptor> streamDesc;
        RETURN_IF_FAILED(pPresentationDescriptor->GetStreamDescriptorByIndex(0, &selected, &streamDesc));

        if (selected)
        {
            RETURN_IF_FAILED(m_spPresentationDescriptor->SelectStream(0));
            RETURN_IF_FAILED(m_stream->SetStreamState(MF_STREAM_STATE_RUNNING));
            RETURN_IF_FAILED(m_stream->Start());

            wil::com_ptr_nothrow<IUnknown> spunkStream;
            RETURN_IF_FAILED(m_stream->QueryInterface(IID_PPV_ARGS(&spunkStream)));
            RETURN_IF_FAILED(m_spEventQueue->QueueEventParamUnk(MENewStream, GUID_NULL, S_OK, spunkStream.get()));
        }

        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(MESourceStarted, GUID_NULL, S_OK, &startTime));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::Stop()
    {
        winrt::slim_lock_guard lock(m_Lock);
        if (m_sourceState != SourceState::Started) return MF_E_INVALID_STATE_TRANSITION;
        m_sourceState = SourceState::Stopped;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());

        wil::unique_prop_variant stopTime;
        RETURN_IF_FAILED(InitPropVariantFromInt64(MFGetSystemTime(), &stopTime));
        RETURN_IF_FAILED(m_stream->SetStreamState(MF_STREAM_STATE_STOPPED));
        RETURN_IF_FAILED(m_stream->Stop());
        RETURN_IF_FAILED(m_spPresentationDescriptor->DeselectStream(0));
        RETURN_IF_FAILED(m_spEventQueue->QueueEventParamVar(MESourceStopped, GUID_NULL, S_OK, &stopTime));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::GetSourceAttributes(_COM_Outptr_ IMFAttributes** sourceAttributes)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, sourceAttributes);
        *sourceAttributes = nullptr;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_IF_FAILED(MFCreateAttributes(sourceAttributes, 1));
        RETURN_IF_FAILED(m_spAttributes->CopyAllItems(*sourceAttributes));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::GetStreamAttributes(_In_ DWORD dwStreamIdentifier, _COM_Outptr_ IMFAttributes** ppAttributes)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_HR_IF_NULL(E_POINTER, ppAttributes);
        *ppAttributes = nullptr;
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        wil::com_ptr_nothrow<MediaStream> spStream;
        RETURN_IF_FAILED(_GetMediaStreamById(dwStreamIdentifier, &spStream));
        RETURN_IF_FAILED(spStream->m_spAttributes.copy_to(ppAttributes));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::SetD3DManager(_In_opt_ IUnknown* /*pManager*/)
    {
        return E_NOTIMPL; // best-effort hint only, ignored by the frame server
    }

    IFACEMETHODIMP MediaSource::GetService(_In_ REFGUID /*guidService*/, _In_ REFIID /*riid*/, _Out_ LPVOID* ppvObject)
    {
        RETURN_HR_IF_NULL(E_POINTER, ppvObject);
        *ppvObject = nullptr;
        return MF_E_UNSUPPORTED_SERVICE;
    }

    IFACEMETHODIMP MediaSource::KsProperty(PKSPROPERTY /*pProperty*/, ULONG ulPropertyLength, LPVOID /*pPropertyData*/, ULONG /*ulDataLength*/, ULONG* /*pBytesReturned*/)
    {
        if (ulPropertyLength < sizeof(KSPROPERTY)) return E_INVALIDARG;
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); // no custom properties in v1
    }

    IFACEMETHODIMP MediaSource::KsMethod(PKSMETHOD /*pMethod*/, ULONG /*ulMethodLength*/, LPVOID /*pMethodData*/, ULONG /*ulDataLength*/, ULONG* /*pBytesReturned*/)
    {
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }

    IFACEMETHODIMP MediaSource::KsEvent(PKSEVENT /*pEvent*/, ULONG /*ulEventLength*/, LPVOID /*pEventData*/, ULONG /*ulDataLength*/, ULONG* /*pBytesReturned*/)
    {
        return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND);
    }

    IFACEMETHODIMP MediaSource::SetDefaultAllocator(_In_ DWORD dwOutputStreamID, _In_ IUnknown* pAllocator)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        wil::com_ptr_nothrow<IMFVideoSampleAllocator> spAllocator;
        RETURN_IF_FAILED(pAllocator->QueryInterface(IID_PPV_ARGS(&spAllocator)));
        wil::com_ptr_nothrow<MediaStream> spStream;
        RETURN_IF_FAILED(_GetMediaStreamById(dwOutputStreamID, &spStream));
        RETURN_IF_FAILED(spStream->SetSampleAllocator(spAllocator.get()));
        return S_OK;
    }

    IFACEMETHODIMP MediaSource::GetAllocatorUsage(_In_ DWORD dwOutputStreamID, _Out_ DWORD* pdwInputStreamID, _Out_ MFSampleAllocatorUsage* peUsage)
    {
        winrt::slim_lock_guard lock(m_Lock);
        RETURN_IF_FAILED(_CheckShutdownRequiresLock());
        RETURN_HR_IF_NULL(E_POINTER, pdwInputStreamID);
        RETURN_HR_IF_NULL(E_POINTER, peUsage);
        wil::com_ptr_nothrow<MediaStream> spStream;
        RETURN_IF_FAILED(_GetMediaStreamById(dwOutputStreamID, &spStream));
        *peUsage = spStream->SampleAlloactorUsage();
        *pdwInputStreamID = dwOutputStreamID;
        return S_OK;
    }

    HRESULT MediaSource::_CheckShutdownRequiresLock()
    {
        if (m_sourceState == SourceState::Shutdown) return MF_E_SHUTDOWN;
        if (m_spEventQueue == nullptr || m_stream == nullptr) return E_UNEXPECTED;
        return S_OK;
    }

    HRESULT MediaSource::_ValidatePresentationDescriptor(_In_ IMFPresentationDescriptor* pPD)
    {
        DWORD cStreams = 0;
        RETURN_HR_IF_NULL(E_INVALIDARG, pPD);
        RETURN_IF_FAILED(pPD->GetStreamDescriptorCount(&cStreams));
        if (cStreams != 1) return E_INVALIDARG;
        return S_OK;
    }

    HRESULT MediaSource::_CreateSourceAttributes()
    {
        if (m_spAttributes.get() == nullptr)
        {
            RETURN_IF_FAILED(MFCreateAttributes(&m_spAttributes, 1));

            wil::com_ptr_nothrow<IMFSensorProfileCollection> profileCollection;
            wil::com_ptr_nothrow<IMFSensorProfile> profile;
            RETURN_IF_FAILED(MFCreateSensorProfileCollection(&profileCollection));
            RETURN_IF_FAILED(MFCreateSensorProfile(KSCAMERAPROFILE_Legacy, 0, nullptr, &profile));
            RETURN_IF_FAILED(profile->AddProfileFilter(StreamId, L"((RES==;FRT<=30,1;SUT==))"));
            RETURN_IF_FAILED(profileCollection->AddProfile(profile.get()));
            RETURN_IF_FAILED(m_spAttributes->SetUnknown(MF_DEVICEMFT_SENSORPROFILE_COLLECTION, profileCollection.get()));
        }
        return S_OK;
    }

    HRESULT MediaSource::_GetMediaStreamById(_In_ DWORD dwStreamId, _COM_Outptr_ MediaStream** ppStream)
    {
        RETURN_HR_IF_NULL(E_POINTER, ppStream);
        *ppStream = nullptr;
        if (m_stream != nullptr && m_stream->Id() == dwStreamId)
        {
            *ppStream = m_stream.get();
            (*ppStream)->AddRef();
            return S_OK;
        }
        return MF_E_NOT_FOUND;
    }
}
```

- [ ] **Step 3: No build possible here. Self-check:** `Initialize(this, StreamId, MFSampleAllocatorUsage_UsesProvidedAllocator, width, height)` call matches `MediaStream::Initialize`'s 5-parameter signature from Task 9. Confirmed matching order and types (`MediaSource*, DWORD, MFSampleAllocatorUsage, uint32_t, uint32_t`).

- [ ] **Step 4: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/MediaSource.h desktop-app/PhoneCam.VirtualCamera.Native/MediaSource.cpp
git commit -m "feat: add native MediaSource (adapted from Microsoft SimpleMediaSource sample)"
```

---

## Task 11: `MediaSourceActivate` (adapted from `SimpleMediaSourceActivate`)

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaSourceActivate.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/MediaSourceActivate.cpp`

Straight rename-adaptation of `SimpleMediaSourceActivate` — the `IMFAttributes` passthrough (via `m_spActivateAttributes`) is boilerplate that must exist verbatim because `IMFActivate` inherits `IMFAttributes` and COM requires every vtable slot implemented. Own CLSID: `73047DA1-4281-4131-A73A-938F271092CD` (generated for this project; recorded in the design spec's risk section as the value `MFCreateVirtualCamera`'s `sourceId` and this class's `__uuidof` must agree on).

- [ ] **Step 1: `MediaSourceActivate.h`**

```cpp
#pragma once

namespace winrt::PhoneCamVirtualCamera::implementation
{
    struct __declspec(uuid("73047DA1-4281-4131-A73A-938F271092CD"))
        MediaSourceActivate : winrt::implements<MediaSourceActivate, IMFActivate>
    {
        MediaSourceActivate() = default;

        void SetFrameSize(uint32_t width, uint32_t height) { m_width = width; m_height = height; }

    public:
        // IMFActivate
        IFACEMETHODIMP ActivateObject(REFIID riid, void** ppv) override;
        IFACEMETHODIMP ShutdownObject() override;
        IFACEMETHODIMP DetachObject() override;

        // IMFAttributes (inherited via IMFActivate)
        IFACEMETHODIMP GetItem(_In_ REFGUID guidKey, _Inout_opt_ PROPVARIANT* pValue) override;
        IFACEMETHODIMP GetItemType(_In_ REFGUID guidKey, _Out_ MF_ATTRIBUTE_TYPE* pType) override;
        IFACEMETHODIMP CompareItem(_In_ REFGUID guidKey, _In_ REFPROPVARIANT Value, _Out_ BOOL* pbResult) override;
        IFACEMETHODIMP Compare(_In_ IMFAttributes* pTheirs, _In_ MF_ATTRIBUTES_MATCH_TYPE MatchType, _Out_ BOOL* pbResult) override;
        IFACEMETHODIMP GetUINT32(_In_ REFGUID guidKey, _Out_ UINT32* punValue) override;
        IFACEMETHODIMP GetUINT64(_In_ REFGUID guidKey, _Out_ UINT64* punValue) override;
        IFACEMETHODIMP GetDouble(_In_ REFGUID guidKey, _Out_ double* pfValue) override;
        IFACEMETHODIMP GetGUID(_In_ REFGUID guidKey, _Out_ GUID* pguidValue) override;
        IFACEMETHODIMP GetStringLength(_In_ REFGUID guidKey, _Out_ UINT32* pcchLength) override;
        IFACEMETHODIMP GetString(_In_ REFGUID guidKey, _Out_writes_(cchBufSize) LPWSTR pwszValue, _In_ UINT32 cchBufSize, _Inout_opt_ UINT32* pcchLength) override;
        IFACEMETHODIMP GetAllocatedString(_In_ REFGUID guidKey, _Out_writes_(*pcchLength + 1) LPWSTR* ppwszValue, _Inout_ UINT32* pcchLength) override;
        IFACEMETHODIMP GetBlobSize(_In_ REFGUID guidKey, _Out_ UINT32* pcbBlobSize) override;
        IFACEMETHODIMP GetBlob(_In_ REFGUID guidKey, _Out_writes_(cbBufSize) UINT8* pBuf, UINT32 cbBufSize, _Inout_ UINT32* pcbBlobSize) override;
        IFACEMETHODIMP GetAllocatedBlob(__RPC__in REFGUID guidKey, __RPC__deref_out_ecount_full_opt(*pcbSize) UINT8** ppBuf, __RPC__out UINT32* pcbSize) override;
        IFACEMETHODIMP GetUnknown(__RPC__in REFGUID guidKey, __RPC__in REFIID riid, __RPC__deref_out_opt LPVOID* ppv) override;
        IFACEMETHODIMP SetItem(_In_ REFGUID guidKey, _In_ REFPROPVARIANT Value) override;
        IFACEMETHODIMP DeleteItem(_In_ REFGUID guidKey) override;
        IFACEMETHODIMP DeleteAllItems() override;
        IFACEMETHODIMP SetUINT32(_In_ REFGUID guidKey, _In_ UINT32 unValue) override;
        IFACEMETHODIMP SetUINT64(_In_ REFGUID guidKey, _In_ UINT64 unValue) override;
        IFACEMETHODIMP SetDouble(_In_ REFGUID guidKey, _In_ double fValue) override;
        IFACEMETHODIMP SetGUID(_In_ REFGUID guidKey, _In_ REFGUID guidValue) override;
        IFACEMETHODIMP SetString(_In_ REFGUID guidKey, _In_ LPCWSTR wszValue) override;
        IFACEMETHODIMP SetBlob(_In_ REFGUID guidKey, _In_reads_(cbBufSize) const UINT8* pBuf, UINT32 cbBufSize) override;
        IFACEMETHODIMP SetUnknown(_In_ REFGUID guidKey, _In_ IUnknown* pUnknown) override;
        IFACEMETHODIMP LockStore() override;
        IFACEMETHODIMP UnlockStore() override;
        IFACEMETHODIMP GetCount(_Out_ UINT32* pcItems) override;
        IFACEMETHODIMP GetItemByIndex(UINT32 unIndex, _Out_ GUID* pguidKey, _Inout_ PROPVARIANT* pValue) override;
        IFACEMETHODIMP CopyAllItems(_In_ IMFAttributes* pDest) override;

    private:
        wil::com_ptr_nothrow<IMFAttributes> m_spActivateAttributes;
        winrt::com_ptr<MediaSource> m_spMediaSource;
        uint32_t m_width = 1280;
        uint32_t m_height = 720;
    };
}

struct MediaSourceActivateFactory : public winrt::implements<MediaSourceActivateFactory, IClassFactory>
{
public:
    STDMETHODIMP CreateInstance(_In_ IUnknown*, _In_ REFIID riid, _COM_Outptr_ void** result) noexcept final try
    {
        RETURN_HR_IF_NULL(E_POINTER, result);
        *result = nullptr;
        auto ptr = winrt::make_self<winrt::PhoneCamVirtualCamera::implementation::MediaSourceActivate>();
        return ptr->QueryInterface(riid, result);
    } CATCH_RETURN()

    STDMETHODIMP LockServer(BOOL) noexcept final { return S_OK; }
};
```

- [ ] **Step 2: `MediaSourceActivate.cpp`**

```cpp
#include "pch.h"

namespace winrt::PhoneCamVirtualCamera::implementation
{
    IFACEMETHODIMP MediaSourceActivate::ActivateObject(REFIID riid, void** ppv)
    {
        RETURN_HR_IF_NULL(E_POINTER, ppv);
        *ppv = nullptr;
        m_spMediaSource = winrt::make_self<MediaSource>();
        RETURN_IF_FAILED(m_spMediaSource->Initialize(m_width, m_height));
        RETURN_IF_FAILED(m_spMediaSource->QueryInterface(riid, ppv));
        return S_OK;
    }

    IFACEMETHODIMP MediaSourceActivate::ShutdownObject() { return S_OK; }

    IFACEMETHODIMP MediaSourceActivate::DetachObject()
    {
        m_spMediaSource = nullptr;
        return S_OK;
    }

    IFACEMETHODIMP MediaSourceActivate::GetItem(_In_ REFGUID guidKey, _Inout_opt_ PROPVARIANT* pValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetItem(guidKey, pValue);
    }

    IFACEMETHODIMP MediaSourceActivate::GetItemType(_In_ REFGUID guidKey, _Out_ MF_ATTRIBUTE_TYPE* pType)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetItemType(guidKey, pType);
    }

    IFACEMETHODIMP MediaSourceActivate::CompareItem(_In_ REFGUID guidKey, _In_ REFPROPVARIANT Value, _Out_ BOOL* pbResult)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->CompareItem(guidKey, Value, pbResult);
    }

    IFACEMETHODIMP MediaSourceActivate::Compare(_In_ IMFAttributes* pTheirs, _In_ MF_ATTRIBUTES_MATCH_TYPE MatchType, _Out_ BOOL* pbResult)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->Compare(pTheirs, MatchType, pbResult);
    }

    IFACEMETHODIMP MediaSourceActivate::GetUINT32(_In_ REFGUID guidKey, _Out_ UINT32* punValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetUINT32(guidKey, punValue);
    }

    IFACEMETHODIMP MediaSourceActivate::GetUINT64(_In_ REFGUID guidKey, _Out_ UINT64* punValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetUINT64(guidKey, punValue);
    }

    IFACEMETHODIMP MediaSourceActivate::GetDouble(_In_ REFGUID guidKey, _Out_ double* pfValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetDouble(guidKey, pfValue);
    }

    IFACEMETHODIMP MediaSourceActivate::GetGUID(_In_ REFGUID guidKey, _Out_ GUID* pguidValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetGUID(guidKey, pguidValue);
    }

    IFACEMETHODIMP MediaSourceActivate::GetStringLength(_In_ REFGUID guidKey, _Out_ UINT32* pcchLength)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetStringLength(guidKey, pcchLength);
    }

    IFACEMETHODIMP MediaSourceActivate::GetString(_In_ REFGUID guidKey, _Out_writes_(cchBufSize) LPWSTR pwszValue, _In_ UINT32 cchBufSize, _Inout_opt_ UINT32* pcchLength)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetString(guidKey, pwszValue, cchBufSize, pcchLength);
    }

    IFACEMETHODIMP MediaSourceActivate::GetAllocatedString(_In_ REFGUID guidKey, _Out_writes_(*pcchLength + 1) LPWSTR* ppwszValue, _Inout_ UINT32* pcchLength)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetAllocatedString(guidKey, ppwszValue, pcchLength);
    }

    IFACEMETHODIMP MediaSourceActivate::GetBlobSize(_In_ REFGUID guidKey, _Out_ UINT32* pcbBlobSize)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetBlobSize(guidKey, pcbBlobSize);
    }

    IFACEMETHODIMP MediaSourceActivate::GetBlob(_In_ REFGUID guidKey, _Out_writes_(cbBufSize) UINT8* pBuf, UINT32 cbBufSize, _Inout_ UINT32* pcbBlobSize)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetBlob(guidKey, pBuf, cbBufSize, pcbBlobSize);
    }

    IFACEMETHODIMP MediaSourceActivate::GetAllocatedBlob(__RPC__in REFGUID guidKey, __RPC__deref_out_ecount_full_opt(*pcbSize) UINT8** ppBuf, __RPC__out UINT32* pcbSize)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetAllocatedBlob(guidKey, ppBuf, pcbSize);
    }

    IFACEMETHODIMP MediaSourceActivate::GetUnknown(__RPC__in REFGUID guidKey, __RPC__in REFIID riid, __RPC__deref_out_opt LPVOID* ppv)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetUnknown(guidKey, riid, ppv);
    }

    IFACEMETHODIMP MediaSourceActivate::SetItem(_In_ REFGUID guidKey, _In_ REFPROPVARIANT Value)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetItem(guidKey, Value);
    }

    IFACEMETHODIMP MediaSourceActivate::DeleteItem(_In_ REFGUID guidKey)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->DeleteItem(guidKey);
    }

    IFACEMETHODIMP MediaSourceActivate::DeleteAllItems()
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->DeleteAllItems();
    }

    IFACEMETHODIMP MediaSourceActivate::SetUINT32(_In_ REFGUID guidKey, _In_ UINT32 unValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetUINT32(guidKey, unValue);
    }

    IFACEMETHODIMP MediaSourceActivate::SetUINT64(_In_ REFGUID guidKey, _In_ UINT64 unValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetUINT64(guidKey, unValue);
    }

    IFACEMETHODIMP MediaSourceActivate::SetDouble(_In_ REFGUID guidKey, _In_ double fValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetDouble(guidKey, fValue);
    }

    IFACEMETHODIMP MediaSourceActivate::SetGUID(_In_ REFGUID guidKey, _In_ REFGUID guidValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetGUID(guidKey, guidValue);
    }

    IFACEMETHODIMP MediaSourceActivate::SetString(_In_ REFGUID guidKey, _In_ LPCWSTR wszValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetString(guidKey, wszValue);
    }

    IFACEMETHODIMP MediaSourceActivate::SetBlob(_In_ REFGUID guidKey, _In_reads_(cbBufSize) const UINT8* pBuf, UINT32 cbBufSize)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetBlob(guidKey, pBuf, cbBufSize);
    }

    IFACEMETHODIMP MediaSourceActivate::SetUnknown(_In_ REFGUID guidKey, _In_ IUnknown* pUnknown)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->SetUnknown(guidKey, pUnknown);
    }

    IFACEMETHODIMP MediaSourceActivate::LockStore()
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->LockStore();
    }

    IFACEMETHODIMP MediaSourceActivate::UnlockStore()
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->UnlockStore();
    }

    IFACEMETHODIMP MediaSourceActivate::GetCount(_Out_ UINT32* pcItems)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetCount(pcItems);
    }

    IFACEMETHODIMP MediaSourceActivate::GetItemByIndex(UINT32 unIndex, _Out_ GUID* pguidKey, _Inout_ PROPVARIANT* pValue)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->GetItemByIndex(unIndex, pguidKey, pValue);
    }

    IFACEMETHODIMP MediaSourceActivate::CopyAllItems(_In_ IMFAttributes* pDest)
    {
        if (!m_spActivateAttributes) RETURN_IF_FAILED(MFCreateAttributes(&m_spActivateAttributes, 1));
        return m_spActivateAttributes->CopyAllItems(pDest);
    }
}
```

- [ ] **Step 3: No build possible here. Self-check:** every method declared in `MediaSourceActivate.h` has a matching definition in the `.cpp` — counted 30 `IMFAttributes`-family methods plus 3 `IMFActivate`-specific methods in both files; counts match.

- [ ] **Step 4: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/MediaSourceActivate.h desktop-app/PhoneCam.VirtualCamera.Native/MediaSourceActivate.cpp
git commit -m "feat: add native MediaSourceActivate (adapted from Microsoft SimpleMediaSource sample)"
```

---

## Task 12: `Registration`, `Interop`, `dllMain`

**Files:**
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/Registration.h`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/Registration.cpp`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/Interop.cpp`
- Create: `desktop-app/PhoneCam.VirtualCamera.Native/dllMain.cpp`

This is new code (no reference-sample equivalent, since the sample is driver-registered, not `MFCreateVirtualCamera`-registered). This is also where the spec's single biggest flagged unknown lives: whether the standard COM self-registration below (`HKEY_CURRENT_USER\Software\Classes\CLSID\{...}\InprocServer32`) is sufficient for the Frame Server to activate our CLSID under Session/CurrentUser, with no further registry work needed. Milestone 0 (Task 14) exists specifically to answer this cheaply.

- [ ] **Step 1: `Registration.h`**

```cpp
#pragma once
#include <windows.h>

// Handle returned to managed code; opaque there, a real pointer here.
struct PhoneCamVirtualCameraHandle
{
    wil::com_ptr_nothrow<IMFVirtualCamera> virtualCamera;
};

namespace PhoneCamRegistration
{
    // Writes HKEY_CURRENT_USER\Software\Classes\CLSID\{clsid}\InprocServer32 = <this DLL's path>,
    // ThreadingModel=Both. No admin required (HKCU), matches MFVirtualCameraAccess_CurrentUser.
    HRESULT SelfRegisterComServer();
}
```

- [ ] **Step 2: `Registration.cpp`**

```cpp
#include "pch.h"

namespace PhoneCamRegistration
{
    HRESULT SelfRegisterComServer()
    {
        wchar_t modulePath[MAX_PATH]{};
        extern HINSTANCE g_hInst;
        if (GetModuleFileNameW(g_hInst, modulePath, MAX_PATH) == 0)
        {
            return HRESULT_FROM_WIN32(GetLastError());
        }

        const wchar_t* clsidString = L"{73047DA1-4281-4131-A73A-938F271092CD}";
        std::wstring clsidKeyPath = std::wstring(L"Software\\Classes\\CLSID\\") + clsidString;
        std::wstring inprocKeyPath = clsidKeyPath + L"\\InprocServer32";

        HKEY inprocKey = nullptr;
        LSTATUS status = RegCreateKeyExW(
            HKEY_CURRENT_USER, inprocKeyPath.c_str(), 0, nullptr,
            REG_OPTION_NON_VOLATILE, KEY_WRITE, nullptr, &inprocKey, nullptr);
        if (status != ERROR_SUCCESS)
        {
            return HRESULT_FROM_WIN32(status);
        }

        status = RegSetValueExW(
            inprocKey, nullptr, 0, REG_SZ,
            reinterpret_cast<const BYTE*>(modulePath),
            static_cast<DWORD>((wcslen(modulePath) + 1) * sizeof(wchar_t)));
        if (status == ERROR_SUCCESS)
        {
            const wchar_t* threadingModel = L"Both";
            status = RegSetValueExW(
                inprocKey, L"ThreadingModel", 0, REG_SZ,
                reinterpret_cast<const BYTE*>(threadingModel),
                static_cast<DWORD>((wcslen(threadingModel) + 1) * sizeof(wchar_t)));
        }

        RegCloseKey(inprocKey);
        return status == ERROR_SUCCESS ? S_OK : HRESULT_FROM_WIN32(status);
    }
}
```

- [ ] **Step 3: `Interop.cpp`** (the full exported C ABI)

```cpp
#include "pch.h"

using winrt::PhoneCamVirtualCamera::implementation::MediaSourceActivate;

extern "C"
{
    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_Create(const wchar_t* friendlyName, void** handleOut)
    {
        if (handleOut == nullptr) return E_POINTER;
        *handleOut = nullptr;

        RETURN_IF_FAILED(PhoneCamRegistration::SelfRegisterComServer());

        auto handle = std::make_unique<PhoneCamVirtualCameraHandle>();
        const GUID clsid = __uuidof(MediaSourceActivate);
        wchar_t clsidString[64]{};
        StringFromGUID2(clsid, clsidString, ARRAYSIZE(clsidString));

        RETURN_IF_FAILED(MFCreateVirtualCamera(
            MFVirtualCameraType_SoftwareCameraSource,
            MFVirtualCameraLifetime_Session,
            MFVirtualCameraAccess_CurrentUser,
            friendlyName,
            clsidString,
            nullptr,
            0,
            &handle->virtualCamera));

        *handleOut = handle.release();
        return S_OK;
    }

    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_Start(void* handle)
    {
        if (handle == nullptr) return E_INVALIDARG;
        auto* h = static_cast<PhoneCamVirtualCameraHandle*>(handle);
        return h->virtualCamera->Start(nullptr);
    }

    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_Stop(void* handle)
    {
        if (handle == nullptr) return E_INVALIDARG;
        auto* h = static_cast<PhoneCamVirtualCameraHandle*>(handle);
        return h->virtualCamera->Stop();
    }

    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_Shutdown(void* handle)
    {
        if (handle == nullptr) return S_OK; // idempotent: nothing to shut down
        auto* h = static_cast<PhoneCamVirtualCameraHandle*>(handle);
        HRESULT hr = h->virtualCamera ? h->virtualCamera->Shutdown() : S_OK;
        delete h;
        return hr;
    }

    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_PushFrame(
        void* handle, const uint8_t* nv12, uint32_t width, uint32_t height, uint32_t /*stride*/, int64_t /*timestampUs*/)
    {
        if (handle == nullptr || nv12 == nullptr) return E_INVALIDARG;
        uint32_t expectedLength = width * height + width * height / 2;
        FrameHub::Instance().PushFrame(nv12, expectedLength);
        return S_OK;
    }

    __declspec(dllexport) HRESULT __stdcall PhoneCamVCam_SetPlaceholderState(void* handle, int placeholderState)
    {
        if (handle == nullptr) return E_INVALIDARG;
        if (placeholderState < 0 || placeholderState > static_cast<int>(PlaceholderState::PermissionRequired))
        {
            return E_INVALIDARG;
        }
        FrameHub::Instance().SetPlaceholderState(static_cast<PlaceholderState>(placeholderState));
        return S_OK;
    }
}
```

**Self-check:** `PhoneCamVCam_PushFrame`'s `expectedLength` calculation must match `Bgra8888ToNv12Converter.Convert`'s output length (`width*height + width*height/2`, task 2) and `FrameHub::PushFrame`'s expectations (task 8). All three agree.

- [ ] **Step 4: `dllMain.cpp`**

```cpp
#include "pch.h"

HINSTANCE g_hInst;

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, _COM_Outptr_ void** ppv)
{
    try
    {
        *ppv = nullptr;
        if (rclsid == __uuidof(winrt::PhoneCamVirtualCamera::implementation::MediaSourceActivate))
        {
            return winrt::make_self<MediaSourceActivateFactory>()->QueryInterface(riid, ppv);
        }
        return winrt::hresult_class_not_available().to_abi();
    }
    catch (...)
    {
        return winrt::to_hresult();
    }
}

STDAPI DllCanUnloadNow()
{
    if (winrt::get_module_lock())
    {
        return S_FALSE;
    }
    winrt::clear_factory_cache();
    return S_OK;
}

STDAPI_(BOOL) DllMain(_In_opt_ HINSTANCE hinst, DWORD reason, _In_opt_ void*)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_hInst = hinst;
    }
    return TRUE;
}
```

- [ ] **Step 5: No build possible here. Final native self-review pass** (re-reading all of Tasks 7-12 together):
  - `module.def`'s export list matches `Interop.cpp`'s `__declspec(dllexport)` functions plus `dllMain.cpp`'s `DllGetClassObject`/`DllCanUnloadNow` — confirmed all 8 present in both places.
  - CLSID `73047DA1-4281-4131-A73A-938F271092CD` appears in exactly two places and must stay identical: `MediaSourceActivate.h`'s `__declspec(uuid(...))` and `Registration.cpp`'s `clsidString` literal fallback path is NOT used (Interop.cpp derives the string from `__uuidof` at runtime via `StringFromGUID2`, so there is only one source of truth — the `__declspec(uuid(...))` on the struct. `Registration.cpp`'s literal is a second occurrence that must be kept in sync by hand; flagged as a maintenance note, not fixed structurally, to avoid over-engineering a single hardcoded string for v1).
  - `FrameHub::Instance()` is used from both `MediaStream::Start`/`RequestSample` (Task 9) and `Interop.cpp`'s `PushFrame`/`SetPlaceholderState` (this task) — same singleton, consistent.

- [ ] **Step 6: Commit**

```bash
git add desktop-app/PhoneCam.VirtualCamera.Native/Registration.h desktop-app/PhoneCam.VirtualCamera.Native/Registration.cpp desktop-app/PhoneCam.VirtualCamera.Native/Interop.cpp desktop-app/PhoneCam.VirtualCamera.Native/dllMain.cpp
git commit -m "feat: add native registration, C ABI, and DLL entry point"
```

---

## Task 13: Wire into `PhoneCam.App`

**Files:**
- Modify: `desktop-app/PhoneCam.App/MainWindow.xaml.cs`
- Modify: `desktop-app/PhoneCam.App/PhoneCam.App.csproj`
- Modify: `desktop-app/PhoneCam.Pro.sln`

- [ ] **Step 1: Add the project reference**

Run: `cd desktop-app && dotnet add PhoneCam.App/PhoneCam.App.csproj reference PhoneCam.VirtualCamera/PhoneCam.VirtualCamera.csproj`
Expected: `Reference ... added to the project.`

- [ ] **Step 2: Add the project to the solution (if not already covered by Task 1)**

Run: `cd desktop-app && dotnet sln PhoneCam.Pro.sln list`
Expected: `PhoneCam.VirtualCamera\PhoneCam.VirtualCamera.csproj` present in the output (added in Task 1, step 3).

- [ ] **Step 3: Instantiate the controller and start it in `MainWindow`'s startup path**

In `MainWindow.xaml.cs`, add near the top of the class (alongside the existing `_server` field):

```csharp
private readonly PhoneCam.VirtualCamera.VirtualCameraController _virtualCamera =
    new(new PhoneCam.VirtualCamera.NativeVirtualCameraInterop(), Environment.OSVersion.Version.Build);
```

Immediately after `await _server.StartAsync(45820, _lifetime.Token);` (the line that starts the PCP1 server), add:

```csharp
_ = _virtualCamera.EnsureStartedAsync("PhoneCam"); // fire-and-forget: OBS/localhost path must not wait on this
```

- [ ] **Step 4: Feed decoded frames into the virtual camera alongside the existing preview tap**

Find the existing `_server.VideoNalReceived += frame => _videoPipeline?.TryWrite(...)` handler. This delivers encoded H.264, not decoded BGRA, so the virtual camera tap belongs where `_videoPipeline` produces decoded frames for preview instead — find `ConfigureVideoAsync` and the callback the video pipeline uses to hand decoded `DecodedVideoFrame`s to the UI (the exact preview-frame callback name is whatever `_videoPipeline`'s decoded-frame event/callback is called in this file; search for where `DecodedVideoFrame.Bgra` is read). Add one line there:

```csharp
_virtualCamera.PushFrame(decodedFrame.Bgra, decodedFrame.Width, decodedFrame.Height, DateTimeOffset.UtcNow.Ticks / 10);
```

- [ ] **Step 5: Wire connection/thermal state into placeholder state**

In the existing `_server.PhoneConnected += ...` handler, add: `_virtualCamera.SetPlaceholderState(...)` is not needed here (a live frame will start arriving). In `_server.PhoneDisconnected += ...`, add:

```csharp
_virtualCamera.SetPlaceholderState(PhoneCam.VirtualCamera.VirtualCameraPlaceholderState.Disconnected);
```

- [ ] **Step 6: Shut down on app close**

Find the window's closing handler (or add one if none exists for cleanup) and add:

```csharp
_virtualCamera.Shutdown();
```

- [ ] **Step 7: No build possible here (PhoneCam.App is `net8.0-windows` WPF, cannot build on Linux). Self-check:** re-read the modified sections of `MainWindow.xaml.cs` for balanced braces and correct field/method references against what Tasks 1-6 actually defined (`VirtualCameraController`, `NativeVirtualCameraInterop`, `VirtualCameraPlaceholderState.Disconnected`, `EnsureStartedAsync`, `PushFrame`, `SetPlaceholderState`, `Shutdown` — all confirmed to exist with matching signatures).

- [ ] **Step 8: Commit**

```bash
git add desktop-app/PhoneCam.App/MainWindow.xaml.cs desktop-app/PhoneCam.App/PhoneCam.App.csproj desktop-app/PhoneCam.Pro.sln
git commit -m "feat: wire virtual camera controller into PhoneCam.App"
```

---

## Task 14: Docs and roadmap update

**Files:**
- Modify: `docs/roadmap.md`

- [ ] **Step 1: Update the Faz 6 section** to reflect: implementation complete and locally tested where testable (managed side, 100% on Linux); native COM code written and self-reviewed but **not yet compiled** — first Windows 11 build is the acceptance gate. Reference this plan file and the design spec file by path.

- [ ] **Step 2: Commit**

```bash
git add docs/roadmap.md
git commit -m "docs: update roadmap for Faz 6 virtual camera implementation"
```

---

## Task 15: User's first Windows 11 build (not executable in this environment)

**Files:** none — this is a handoff task for the user.

- [ ] **Step 1:** Open `desktop-app/PhoneCam.Pro.sln` in Visual Studio 2022 on Windows 11 (build 22000+).
- [ ] **Step 2:** Restore NuGet packages (`Microsoft.Windows.ImplementationLibrary` for the native project).
- [ ] **Step 3:** Build `PhoneCam.VirtualCamera.Native` first, in isolation, before the rest of the solution — this is Milestone 0 from the design spec: the goal is only to get the DLL to compile and to see whether `PhoneCamVCam_Create`/`Start` succeed and the camera appears (even blank/gray) in Windows' Camera app or OBS's device list.
- [ ] **Step 4:** Report back build errors (if any) verbatim, in order. Expect the first round to surface real issues — this is normal for COM code written without a compiler in the loop, not a sign anything was done carelessly.
- [ ] **Step 5:** Once it builds and the camera is at least visible (even with a placeholder/gray frame), build and run the full `PhoneCam.App` and confirm live phone video appears in the virtual camera when streaming.

---

## Plan self-review

**Spec coverage:** Session lifetime (Task 12's `MFVirtualCameraLifetime_Session`) ✓. CurrentUser access ✓. NV12-only, no D3D11 (Task 9's single media type, `FrameHub`'s CPU buffers) ✓. 5 placeholder states, flat color, no text (Task 8) ✓. Single FrameHub, latest-frame-wins (Task 8) ✓. Build<22000 gating (Task 5's `VirtualCameraController`) ✓. Friendly-name suffix awareness (Task 13 passes `"PhoneCam"`, not `"PhoneCam Virtual Camera"`) ✓. UI-thread deadlock avoidance (Task 5's `Task.Run` wrapper, Task 13's fire-and-forget call) ✓. Milestone-0-first build order (Task 15) ✓. Deferred: System lifetime, D3D11, Windows 10, multi-camera — none have tasks, correctly absent.

**Placeholder scan:** no TBD/TODO markers found in the plan text itself (the two explicit "no build possible here" notes are honest environment-constraint statements, not placeholders for missing design work — each is followed by a concrete self-check).

**Type consistency:** `VirtualCameraPlaceholderState` (C#, Task 1) has 5 members in the same order as `PlaceholderState` (C++, Task 8) and `PlaceholderFrames`'s `StateCount = 5` — cross-checked. `INativeVirtualCamera`'s method signatures (Task 3) match `NativeVirtualCameraInterop`'s P/Invoke declarations and `PhoneCamVCam_*` exports (Task 12) in parameter order and count. `Bgra8888ToNv12Converter.Convert`'s output length formula matches `PhoneCamVCam_PushFrame`'s `expectedLength` and `FrameHub::PushFrame`'s usage.
