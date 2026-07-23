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
