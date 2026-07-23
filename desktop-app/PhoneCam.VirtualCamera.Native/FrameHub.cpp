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
