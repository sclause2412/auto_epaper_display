# EPD2 v1 -- Binary Format Specification

This document describes the existing EPD2 binary format. The `v1` label
identifies this document; the binary format does not encode a version.

## Header

The EPD2 body begins with a five-byte header:

| Offset |  Length | Content                               |
| -----: | ------: | ------------------------------------- |
|      0 | 2 bytes | Width as unsigned big-endian integer  |
|      2 | 2 bytes | Height as unsigned big-endian integer |
|      4 |  1 byte | Number of color planes                |

The header contains neither magic bytes nor color names. The ordered color
configuration must be known externally.

## Color planes

The header is followed by one uncompressed 1-bit plane for each declared color,
in the order of the externally supplied color configuration.

Each plane is row-major, with pixels packed **LSB-first** within each byte.
Pixels are packed continuously across row boundaries. White is represented by
an unset bit in every plane. Each color is represented by a set bit in its
matching plane; a pixel must not be set in more than one plane.

The size of each plane is rounded up to a whole number of bytes:

```text
planeSize = ceil(width * height / 8)
totalSize = 5 + (planeSize * colorCount)
```

Examples:

- 800 x 480, two colors: `5 + (48,000 * 2) = 96,005` bytes.
- 800 x 480, one color: `5 + 48,000 = 48,005` bytes.
- 10 x 10, one color: `5 + ceil(100 / 8) = 18` bytes.
