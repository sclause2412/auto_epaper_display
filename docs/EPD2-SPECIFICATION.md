# EPD2 -- Binary Format Specifications

EPD2 represents images as ordered 1-bit color planes. The versions below
define their own headers, plane records and validation rules.

- [EPD2 v1](./EPD2_v1.md): uncompressed planes with a five-byte header. The
  header contains no magic or version identifier.
- [EPD2 v2](./EPD2_v2.md): block-encoded planes with an `EPD2` magic header
  and version byte `02`. Its blocks support streaming with bounded decoder
  memory.

The applicable version must be known by the consumer; v1 does not identify
itself in the file. Defining a format version does not imply that every
producer or consumer supports it.
