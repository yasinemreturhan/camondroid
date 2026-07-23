#include "pch.h"

PlaceholderFrames::PlaceholderFrames(uint32_t width, uint32_t height)
    : m_width(width)
    , m_height(height)
    , m_bufferSize(width * height + width * height / 2)
{
    // Flat, distinguishable colors per state. No text rendering in v1 (see design spec).
    struct ColorSpec { uint8_t y, u, v; };
    const ColorSpec colors[StateCount] = {
        { 96,  128, 128 },  // WaitingForPhone: dark gray
        { 60,  128, 128 },  // Disconnected: darker gray
        { 128, 128, 128 },  // SwitchingCamera: mid gray
        { 150, 90,  200 },  // Overheated: warm/orange-leaning tint
        { 110, 200, 90  },  // PermissionRequired: cool tint
    };

    for (int i = 0; i < StateCount; i++)
    {
        m_buffers[i] = std::make_unique<uint8_t[]>(m_bufferSize);
        Fill(m_buffers[i].get(), colors[i].y, colors[i].u, colors[i].v);
    }
}

void PlaceholderFrames::Fill(uint8_t* buffer, uint8_t lumaValue, uint8_t chromaU, uint8_t chromaV) const
{
    uint32_t ySize = m_width * m_height;
    memset(buffer, lumaValue, ySize);
    for (uint32_t i = 0; i < ySize / 2; i += 2)
    {
        buffer[ySize + i] = chromaU;
        buffer[ySize + i + 1] = chromaV;
    }
}

const uint8_t* PlaceholderFrames::BufferFor(PlaceholderState state) const
{
    return m_buffers[static_cast<int>(state)].get();
}
