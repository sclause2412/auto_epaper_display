# EPD2 -- Firmware Streaming Requirements

These requirements describe the existing V1 firmware's use of the shared
[HTTP interface](./EPD2-HTTP-INTERFACE.md). It does not send a version
parameter, so the interface defaults to [EPD2 v1](./EPD2_v1.md). This firmware
does not inspect the metadata version and does not support
[EPD2 v2](./EPD2_v2.md).

The display is compatible with the ESP32 firmware and color-plane e-paper
protocol. Its resolution is configurable per request, and the color mode uses
one or more logical color planes. The display is responsible for converting
logical polarity and controller representation as required by its hardware.
The existing 800 x 480 display remains compatible with the 1-bit-per-pixel,
LSB-first convention, but receives a header before its two planes.

The firmware must:

- send all display parameters and the API key in a POST request;
- include content ID, width, height, and ordered colors;
- validate the metadata header values and declared color count;
- require and preserve the `response_id`;
- send the response ID with the binary image POST;
- read the five-byte header separately from the image planes;
- validate `width`, `height`, and `colorCount` against the configured display;
- validate the exact body size:
  `5 + ceil(width * height / 8) * colorCount`;
- stream each plane with a fixed, bounded buffer;
- never allocate a full image buffer proportional to width, height, or number
  of colors;
- compute the image SHA-256 over the complete body, including the header;
- cache only the image hash after a complete transfer and successful refresh.

Plane and polarity conversion remains hardware-specific. The firmware must
transform LSB-first logical bytes as required by the actual controller.

For unexpected width, height, or color count, reject without refresh. For an
incorrect body length or interrupted stream, reject and do not update the
volatile image hash. A controller refresh failure must not update the cached
image hash. If the server is unreachable, retry according to firmware policy.

Physical-device requirements are recorded in [HARDWARE.md](./HARDWARE.md).
