#pragma once

#include <stddef.h>
#include <stdint.h>

#ifndef EPD2_FORMAT_VERSION
#error "EPD2_FORMAT_VERSION must be set by the selected PlatformIO environment"
#endif

#if EPD2_FORMAT_VERSION != 1 && EPD2_FORMAT_VERSION != 2
#error "EPD2_FORMAT_VERSION must be 1 or 2"
#endif

static constexpr size_t EPD2_WIDTH = 800;
static constexpr size_t EPD2_HEIGHT = 480;
static constexpr uint8_t EPD2_COLOR_COUNT = 2;
static constexpr char EPD2_COLORS[] = "black|red";
static constexpr size_t EPD2_PLANE_BYTES = EPD2_WIDTH * EPD2_HEIGHT / 8;
static constexpr size_t EPD2_TRANSFER_BUFFER_SIZE = 512;
static constexpr uint8_t EPD2_SELECTED_VERSION = EPD2_FORMAT_VERSION;

struct Epd2Sizes
{
  size_t planeBytes;
  size_t bodyBytes;
};

struct PlaneChunkSplit
{
  bool valid;
  size_t firstOffset;
  size_t firstLength;
  size_t secondOffset;
  size_t secondLength;
};

using Epd2ReadByte = bool (*)(void *context, uint8_t *value);
using Epd2WriteBytes = bool (*)(void *context, const uint8_t *data,
                                size_t length);

bool calculateEpd2Sizes(uint16_t width, uint16_t height, uint8_t colorCount,
                        Epd2Sizes &sizes);
PlaneChunkSplit splitPlaneChunk(size_t totalOffset, size_t chunkLength,
                                size_t planeBytes, uint8_t colorCount);
uint8_t reverseByteBits(uint8_t value);
bool decodeEpd2V2Plane(uint32_t encodedBytes, size_t decodedBytes,
                       uint8_t validLastByteMask,
                       void *readerContext, Epd2ReadByte readByte,
                       void *writerContext, Epd2WriteBytes writeBytes);
