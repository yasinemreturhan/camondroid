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
