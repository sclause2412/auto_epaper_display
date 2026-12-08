# PHP backend

The backend generates EPD2 images for display configurations submitted by
multiple devices and exposes metadata and binary image data through the EPD2
API. The formats are defined in [EPD2_v1.md](./EPD2_v1.md) and
[EPD2_v2.md](./EPD2_v2.md); the shared delivery contract is in
[EPD2-HTTP-INTERFACE.md](./EPD2-HTTP-INTERFACE.md).

Requests without `VERSION` receive V1. `VERSION=2` selects the current V2
block format, with separate cache and response-ID entries from V1.

This PHP backend is a demo/reference implementation, not a complete content
service for every deployment. Its V2 encoder uses one Literal block per plane.
The output is valid but not necessarily compact: this example does not follow
the V2 specification's block-selection requirement. In particular, it does not
consider Repeat, Copy or Zero-Run blocks. An independent backend must consider
Literal, Repeat, Copy and Zero-Run blocks rather than defaulting to Literal.
It should use an efficient, bounded block-encoding strategy rather than
exhaustively searching when that would cost disproportionate time for
marginal savings. It must also correctly implement and validate the selected
EPD2 format and the shared HTTP contract.

The demo validates only its own single-Literal-block representation; it is not
a general-purpose validator for arbitrary valid V2 files.

## Requirements

- PHP 8.3 or newer
- PHP GD extension
- Writable `backend/storage/` directory

There are no third-party PHP dependencies.

The example image cache is keyed by content ID, width, height, ordered colors,
version, and date where applicable. A 10 x 10, one-color example is useful for
protocol tests. Both versions use 1-bit-per-pixel color planes and LSB-first
packing. V1 prepends the 5-byte width/height/color-count header. The backend's
V2 output uses the 10-byte magic/version/dimensions/color-count header and
one length-prefixed, block-encoded record per color.

Example images can be generated as test material for checking an EPD2
implementation, including metadata and binary image delivery. Their content
and IDs are demo fixtures, not required application content.

Run `php docs/examples.php` to generate the example PNGs in `docs/examples/`.
The script requires PHP GD and creates examples at all supported resolutions
and color counts. It generates solid fills, checkerboards, stripes, and
geometric shape compositions; the `shapes` pattern is an approximation.
Pass an optional output directory as the first argument to choose another
location.

The demo assigns content ID 0 to a white-background example with the English
weekday name (for example `Tuesday`) above the date in `DD.MM.YYYY` format.
At the reference 800 x 480 size, the weekday is centered around y=190 and the
date around y=300.

The demo assigns content ID 1 to the same layout with a German weekday name
(for example `Dienstag`). Both demo variants change their cache entry when
the server date changes. These IDs and date examples are not reserved by EPD2
or required by the HTTP interface. An independent backend may use its own
content IDs and content, or omit these demo examples entirely.

For these demo images, exactly one supported logical color is used for both
text blocks. With two or more supported colors, the weekday is red and the date
is black; additional colors from the third position onward are ignored. The
display supplies the plane order through the pipe-separated color string.

## API

- `POST /api/display/current` (also `GET`) returns `hash`, `response_id`,
  `width`, `height`, `format`, `version`, `size`, and `url`.
- `POST /api/display/image` (also `GET`) requires `response_id` and returns
  the matching EPD2 body as `application/octet-stream`.

Metadata requests accept `CONTENT_ID`/`content_id`, `WIDTH`/`width`,
`HEIGHT`/`height`, and `COLORS`/`colors`. They optionally accept
`VERSION`/`version`: `1` or `2`; an omitted version defaults to V1, and an
explicit empty or unsupported value returns `400 Bad Request`. The image size
is the actual length of the generated body; V2 length depends on its blocks.

Both endpoints require the `X-API-Key` HTTP header or the `API_KEY`/`api_key`
field. Invalid or missing keys receive `403 Forbidden`. The image endpoint
requires a valid `response_id`; missing or unknown IDs receive `404`.
ETag/If-None-Match support remains optional.

Configure the backend key in the backend configuration. Replace any
development key before deployment and keep production configuration private.
Do not send keys in URL parameters or write them to logs. Use HTTPS in
production.

Example request (replace the placeholder with the configured key):

```sh
curl -X POST \
  -H 'X-API-Key: YOUR_CONFIGURED_KEY' \
  -d 'CONTENT_ID=1&WIDTH=800&HEIGHT=480&COLORS=black|red' \
  https://example.invalid/api/display/current

curl -X POST \
  -H 'X-API-Key: YOUR_CONFIGURED_KEY' \
  -d 'RESPONSE_ID=RESPONSE_ID_FROM_METADATA' \
  https://example.invalid/api/display/image
```

The backend does not provide an upload or image-generation API.
