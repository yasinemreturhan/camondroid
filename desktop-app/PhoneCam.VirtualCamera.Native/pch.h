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
#include <string>
#include <memory>

#define RESULT_DIAGNOSTICS_LEVEL 4

#include <wil/cppwinrt.h>
#include <wil/result.h>
#include <wil/com.h>

#include "FrameHub.h"
#include "PlaceholderFrames.h"
#include "MediaStream.h"
#include "MediaSource.h"
#include "MediaSourceActivate.h"
#include "Registration.h"

namespace winrt
{
    template<> bool is_guid_of<IMFMediaSourceEx>(guid const& id) noexcept;
    template<> bool is_guid_of<IMFMediaStream2>(guid const& id) noexcept;
    template<> bool is_guid_of<IMFActivate>(guid const& id) noexcept;
}
