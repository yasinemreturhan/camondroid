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
