#include "epd2_stream.h"

#include <limits.h>

namespace
{
class V2PlaneDecoder
{
public:
  V2PlaneDecoder(uint32_t encodedBytes, size_t decodedBytes,
                 uint8_t validLastByteMask,
                 void *readerContext, Epd2ReadByte readByte,
                 void *writerContext, Epd2WriteBytes writeBytes)
      : encodedRemaining_(encodedBytes), decodedBytes_(decodedBytes),
        validLastByteMask_(validLastByteMask),
        readerContext_(readerContext), readByte_(readByte),
        writerContext_(writerContext), writeBytes_(writeBytes)
  {
  }

  bool decode()
  {
    if (decodedBytes_ == 0 || readByte_ == nullptr || writeBytes_ == nullptr)
      return false;

    while (encodedRemaining_ > 0)
    {
      uint8_t control = 0;
      if (!readEncodedByte(control))
        return false;

      const uint8_t type = control >> 6;
      if (type == 2)
      {
        if (!decodeCopy(control))
          return false;
        continue;
      }

      size_t length = control & 0x1F;
      if (length > decodedBytes_ ||
          ((control & 0x20) != 0 && !readExtendedLength(length)))
        return false;
      if (length > decodedBytes_ - decodedProduced_)
        return false;

      if (type == 0)
      {
        for (size_t i = 0; i < length; ++i)
        {
          uint8_t value = 0;
          if (!readEncodedByte(value) || !append(value))
            return false;
        }
      }
      else if (type == 1)
      {
        uint8_t value = 0;
        if (!readEncodedByte(value) || !appendRepeated(value, length))
          return false;
      }
      else if (!appendRepeated(0, length))
      {
        return false;
      }
    }

    return decodedProduced_ == decodedBytes_;
  }

private:
  uint32_t encodedRemaining_;
  size_t decodedBytes_;
  uint8_t validLastByteMask_;
  size_t decodedProduced_ = 0;
  void *readerContext_;
  Epd2ReadByte readByte_;
  void *writerContext_;
  Epd2WriteBytes writeBytes_;
  bool readEncodedByte(uint8_t &value)
  {
    if (encodedRemaining_ == 0 || !readByte_(readerContext_, &value))
      return false;
    --encodedRemaining_;
    return true;
  }

  bool readExtendedLength(size_t &length)
  {
    const size_t maximum = decodedBytes_;
    uint8_t byte = 0;
    do
    {
      if (!readEncodedByte(byte))
        return false;
      const size_t digit = byte & 0x7F;
      if (length > maximum / 128 ||
          (length == maximum / 128 && digit > maximum % 128))
        return false;
      length = length * 128 + digit;
    } while ((byte & 0x80) != 0);
    return true;
  }

  bool append(uint8_t value)
  {
    if (decodedProduced_ == decodedBytes_ - 1 &&
        (value & static_cast<uint8_t>(~validLastByteMask_)) != 0)
      return false;
    if (!writeBytes_(writerContext_, &value, 1))
      return false;
    ++decodedProduced_;
    return true;
  }

  bool appendRepeated(uint8_t value, size_t count)
  {
    while (count > 0)
    {
      if (!append(value))
        return false;
      --count;
    }
    return true;
  }

  bool decodeCopy(uint8_t control)
  {
    const size_t templateLength = control & 0x3F;
    uint8_t repetitions = 0;
    if (!readEncodedByte(repetitions))
      return false;

    uint8_t copyTemplate[63];
    for (size_t i = 0; i < templateLength; ++i)
    {
      if (!readEncodedByte(copyTemplate[i]))
        return false;
    }

    const size_t produced = templateLength * repetitions;
    if (produced > decodedBytes_ - decodedProduced_)
      return false;

    for (uint8_t repeat = 0; repeat < repetitions; ++repeat)
    {
      for (size_t i = 0; i < templateLength; ++i)
      {
        if (!append(copyTemplate[i]))
          return false;
      }
    }
    return true;
  }

};
} // namespace

bool calculateEpd2Sizes(uint16_t width, uint16_t height, uint8_t colorCount,
                        Epd2Sizes &sizes)
{
  if (width == 0 || height == 0 || colorCount == 0 ||
      static_cast<size_t>(width) > SIZE_MAX / static_cast<size_t>(height))
  {
    return false;
  }

  const size_t pixels = static_cast<size_t>(width) * height;
  if (pixels > SIZE_MAX - 7)
  {
    return false;
  }

  const size_t planeBytes = (pixels + 7) / 8;
  if (planeBytes > (SIZE_MAX - 5) / colorCount)
  {
    return false;
  }

  sizes.planeBytes = planeBytes;
  sizes.bodyBytes = 5 + planeBytes * colorCount;
  return true;
}

PlaneChunkSplit splitPlaneChunk(size_t totalOffset, size_t chunkLength,
                                size_t planeBytes, uint8_t colorCount)
{
  PlaneChunkSplit split{};
  if (planeBytes == 0 || colorCount == 0 ||
      planeBytes > SIZE_MAX / colorCount)
  {
    return split;
  }

  const size_t totalBytes = planeBytes * colorCount;
  if (totalOffset >= totalBytes || chunkLength > totalBytes - totalOffset)
    return split;

  split.valid = true;
  if (totalOffset < planeBytes)
  {
    split.firstOffset = totalOffset;
    split.firstLength = chunkLength < planeBytes - totalOffset
                            ? chunkLength
                            : planeBytes - totalOffset;
    split.secondLength = chunkLength - split.firstLength;
    split.secondOffset = 0;
  }
  else
  {
    split.secondOffset = totalOffset - planeBytes;
    split.secondLength = chunkLength;
  }
  return split;
}

uint8_t reverseByteBits(uint8_t value)
{
  value = static_cast<uint8_t>((value >> 4) | (value << 4));
  value = static_cast<uint8_t>(((value & 0xCC) >> 2) | ((value & 0x33) << 2));
  return static_cast<uint8_t>(((value & 0xAA) >> 1) | ((value & 0x55) << 1));
}

bool decodeEpd2V2Plane(uint32_t encodedBytes, size_t decodedBytes,
                       uint8_t validLastByteMask,
                       void *readerContext, Epd2ReadByte readByte,
                       void *writerContext, Epd2WriteBytes writeBytes)
{
  return V2PlaneDecoder(encodedBytes, decodedBytes, validLastByteMask,
                        readerContext, readByte, writerContext, writeBytes)
      .decode();
}
