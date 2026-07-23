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
