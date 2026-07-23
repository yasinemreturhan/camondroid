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
