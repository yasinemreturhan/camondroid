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
