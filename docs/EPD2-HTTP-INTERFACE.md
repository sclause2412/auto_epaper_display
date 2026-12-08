# EPD2 -- Shared HTTP Interface

**Status:** Implemented by the backend; firmware version-aware support is
required before a display requests V2.
**Purpose:** Binding HTTP, caching and delivery interface shared by the PHP
backend and ESP32 firmware.

This interface specifies delivery of [EPD2 v1](./EPD2_v1.md) and
[EPD2 v2](./EPD2_v2.md). The existing V1 firmware does not request or inspect
a version and continues to use V1. See
[EPD2-FIRMWARE-STREAMING.md](./EPD2-FIRMWARE-STREAMING.md) for its requirements.

The display declares its width, height and ordered, pipe-separated color
configuration, for example `black|red`. The color names are known from the
display request and must not affect image suitability if they differ; the
existing V1 firmware validates width, height and color count.

This interface defines transport and format behavior, not a mandatory content
catalog. Content IDs are application-defined: the `0` and `1` weekday/date
examples below describe the PHP demo backend only. Another backend may use
different IDs and content or omit those examples entirely. It must still
correctly implement the EPD2 version it advertises and the applicable
requirements in this interface.

## 1. HTTP interface

### 1.1 Authentication

Both display endpoints require a shared API key. It may be supplied through
the `X-API-Key` header or an `API_KEY`/`api_key` POST field. The header is
preferred. API keys must not be placed in URL query parameters. The backend
must compare the supplied value with its configured key using a
timing-safe comparison.

Missing or invalid keys return `403 Forbidden`. Authentication is required
before metadata or ETag processing.

Clients must not put the key in normal URLs or logs. Public deployments should
use HTTPS and keep production keys out of source control.

### 1.2 Display request parameters

`POST /api/display/current` is the preferred request method. `GET` is also
accepted for compatibility.

Parameters:

| Name | Required | Description |
|---|---:|---|
| `API_KEY` or `api_key` | yes | Shared API key |
| `CONTENT_ID` or `content_id` | yes | Integer content selector |
| `WIDTH` or `width`, `display_width` | yes | Display width in pixels |
| `HEIGHT` or `height`, `display_height` | yes | Display height in pixels |
| `COLORS` or `colors`, `color_config`, `display_colors` | yes | Ordered `\|`-separated color names |
| `VERSION` or `version` | no | EPD2 format version: `1` or `2`; defaults to `1` when absent |

When `VERSION` is absent, the server must select V1. An explicitly supplied
value other than `1` or `2`, including an empty value, is invalid and returns
`400 Bad Request`; it must not silently fall back to V1. The server must
generate or retrieve the requested version and return its matching metadata
and image.

### Demo content in this PHP backend

The PHP demo backend maps `CONTENT_ID=0` and `CONTENT_ID=1` to these example
image variants; these mappings are not requirements for other implementations:

- `CONTENT_ID=0` -- legacy example:
  - A white background.
  - The English weekday name from the server date, for example `Tuesday`,
    rendered as a large, horizontally and vertically centered text block.
  - The date in `DD.MM.YYYY` format, for example `24.11.2026`, rendered
    below the weekday.
  - For the reference 800 x 480 layout, the weekday block is centered around
    y=190 and the date block around y=300.
- `CONTENT_ID=1` -- German weekday example:
  - The same white background and layout as content ID 0.
  - The German weekday name, for example `Dienstag`, instead of the English
    weekday name.
  - The same date in `DD.MM.YYYY` format below it.

The demo server uses the current server date. Its weekday/date cache therefore
belongs to both a content ID and the date. This demo returns `404 Not Found`
for unknown content IDs; other backends define their own supported content IDs.

The display size is determined by width and height. The server receives
`COLORS`, accepts only supported display sizes and color configurations for
the example implementation, and generates or retrieves the matching EPD2 file.

For both demo content IDs:

- Exactly one supported logical color (`black` or `red`): render both text
  blocks in that single color.
- Two or more supported logical colors: render the weekday in red and the date
  in black. Additional colors in the third and later positions are ignored.
- For example, `black|red|yellow` uses black and red planes and ignores
  `yellow`; `red|black` also renders red text and black text, while the plane
  order remains `red`, then `black`.
- Color names in `COLORS` determine plane order. Positive or negative polarity
  is handled by the display firmware and is not encoded in this string.

### 1.3 Metadata response

Success: `200 OK`, `Content-Type: application/json`

```json
{
  "hash": "HEX_SHA256",
  "response_id": "HEX_SHA256",
  "width": 800,
  "height": 480,
  "format": "EPD2",
  "version": 1,
  "size": 96005,
  "url": "/api/display/image"
}
```

Fields:

- `hash`: SHA-256 of the complete binary transport body, including the header.
- `response_id`: 64-character SHA-256 identifier derived from the
  configuration, including its selected format version as defined below.
- `width`, `height`: requested display dimensions.
- `format`: always `EPD2`.
- `version`: selected format version as a JSON integer, `1` or `2`.
- `size`: exact EPD2 body length.
- `url`: binary image endpoint.

The `response_id` is a cache and lookup key for the configuration. It is not
the image hash. A weekday/date image may change during the day; such content
may require a new image hash while keeping the same response ID.

A version-aware client must reject metadata whose `version` does not match
its selected version. V2 clients must also validate the binary magic and
version byte. V1 contains no version identifier in its binary header, so its
version cannot be verified from that header alone. The returned `size` is the
actual encoded body length; it must not be derived using V1's uncompressed
size formula for V2.

Existing V1 firmware sends no version parameter and ignores the new metadata
field. The default therefore preserves its V1 response without changing that
firmware. A V2 image must not be delivered for a V1 request: old firmware
cannot identify V2 from the metadata and may reject or misinterpret the data.

### 1.4 Binary image

`POST /api/display/image` is the preferred request. `GET` is accepted for
compatibility.

The request requires authentication and a `RESPONSE_ID` or `response_id`
parameter. Missing or unknown response IDs return `404 Not Found`.

Success:

- Status: `200 OK`
- Content-Type: `application/octet-stream`
- Body: exactly the EPD2 body described by the matching metadata
- No JSON wrapper or extra file header

For ETag support, the server may return `304 Not Modified` when `If-None-Match`
matches the image `hash`. Authentication and a valid response ID are still
required.

The response ID lookup must use an in-memory or server-side cache entry that
contains width, height, ordered colors, content ID, selected format version,
and current EPD2 file metadata. It must never permit an arbitrary response ID
to map to another device's configuration or format version.

## 2. Cache and consistency

The server must generate or cache an EPD2 file for each unique combination of:

- content ID
- width
- height
- ordered color configuration
- EPD2 format version
- date/content version, where required

The cache key may be derived from the response ID and content date. Generation
must finish and validate the complete file before it becomes available.

The server must ensure metadata and image delivery use the same version:

1. Generate the complete PNG and EPD2 body.
2. Validate header and exact body length.
3. Calculate SHA-256 over the complete body, including the header.
4. Publish or atomically replace the cache entry.
5. Return the response ID and hash only after publication succeeds.

Invalid or unsupported requests must not publish false metadata or binary data.

## 3. Hash and response ID rules

- Algorithm: SHA-256.
- Image hash input: exact EPD2 body, starting with the header.
- Image hash output: 64 lowercase or hexadecimal ASCII characters.
- Response ID input for V1: canonical configuration string
  `content_id=<id>|width=<width>|height=<height>|colors=<pipe-separated-colors>`.
  This preserves existing V1 response IDs whether version `1` is explicit or
  omitted.
- Response ID input for V2: the same canonical string with `|version=2`
  appended. V1 and V2 must not share a response ID or cache entry.
- Response ID output: 64-character SHA-256 hexadecimal value.
- Neither HTTP metadata nor filenames are included in the image hash.
- The response ID must not include the API key or any secret.

## 4. Error cases

- Missing or invalid API key: `403 Forbidden`.
- An explicitly invalid or unsupported format version: `400 Bad Request`.
- Unsupported content ID or invalid configuration: `400` or `404` as
  appropriate.
- Missing or unknown response ID: `404 Not Found`.
- Unexpected width, height, or color count: reject without refresh.
- Incorrect body length or interrupted stream: reject and do not update the
  volatile image hash.
- Controller refresh failure: do not cache the image hash.
- Server unreachable: retry according to firmware policy.

## 5. Change management

This file is the shared delivery interface agreement. Any change to header
layout, width/height encoding, color count, plane order, byte encoding, file
length, hash calculation, response ID, or API parameters must first be
documented in the appropriate format and interface documents and then adopted
by the relevant implementations. Existing V1 firmware remains unchanged.
