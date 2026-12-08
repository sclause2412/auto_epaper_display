# EPD2 -- Firmware Streaming Requirements

Each firmware build selects exactly one EPD2 version using its PlatformIO
environment. The selected version is sent with the metadata request, and the
firmware rejects metadata or binary data for any other version. The current
`esp32-v2` environment uses [EPD2 v2](./EPD2_v2.md); `esp32-v1` retains the
uncompressed [EPD2 v1](./EPD2_v1.md) implementation for controllers that need
it. A device never negotiates or falls back between versions.

The display declares its width, height and ordered, pipe-separated color
configuration, for example `black|red`. The color names are known from the
display request. The display is responsible for converting logical polarity
and controller representation as required by its hardware.

All builds must:

- send content ID, dimensions, ordered colors and the selected version in the
  metadata POST;
- require metadata whose version, dimensions, format, response ID, hash and
  body size match the selected firmware configuration;
- send the returned `response_id` with the image POST;
- validate the binary header against the configured dimensions and color
  count;
- compute SHA-256 over the complete body and compare it with metadata;
- reject an incorrect body length, truncated stream, trailing data or
  interrupted transfer, without refreshing the display or updating the image
  hash cache;
- use fixed, bounded buffers and never allocate a complete image or plane;
- update the cached image hash only after a successful display refresh.

V1 reads its five-byte header and streams its uncompressed planes in fixed
chunks. V2 validates the ten-byte magic/version/dimensions/color-count header,
then decodes each length-bounded plane record as it arrives. Its block decoder
uses no complete payload or plane buffer; Copy templates are limited to 63
bytes. V2 also validates decoded plane sizes and the unused high bits of the
last byte when the pixel count is not byte-aligned.

Plane order and polarity conversion remain hardware-specific. The current
800 x 480 controller accepts the configured `black|red` order.

Physical-device requirements are recorded in [HARDWARE.md](./HARDWARE.md).
