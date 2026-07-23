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
