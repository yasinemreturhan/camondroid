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
