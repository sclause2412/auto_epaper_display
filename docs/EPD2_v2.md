# EPD2 v2 -- Binary Format Specification

EPD2 v2 stores one or more logical 1-bit color planes in a byte stream. Each
plane is stored independently as a sequence of blocks. A decoder can process
the stream sequentially without buffering a complete image or plane.

## 1. File header

All multibyte integers in this format are unsigned and big-endian.

| Offset |  Length | Content                                            |
| -----: | ------: | -------------------------------------------------- |
|      0 | 4 bytes | Magic: ASCII `EPD2` (`45 50 44 32` in hexadecimal) |
|      4 |  1 byte | Version: `02` in hexadecimal                       |
|      5 | 2 bytes | Width in pixels                                    |
|      7 | 2 bytes | Height in pixels                                   |
|      9 |  1 byte | Number of color planes                             |

Width, height, and the number of planes must each be greater than zero. The
header contains no color names. The ordered color configuration must be known
externally and must contain exactly the declared number of planes.

## 2. Logical color planes

The file header is followed by one plane record for each declared color, in
the order of the externally supplied color configuration. After decoding,
every plane has:

```text
pixelCount = width * height
planeSize  = ceil(pixelCount / 8)
```

Each plane is row-major, with pixels packed **LSB-first** within each byte.
Pixels are packed continuously across row boundaries, not padded at the end
of each row. If the last byte contains fewer than eight pixels, its unused
high-order bits must be zero.

White is represented by an unset bit in every plane. Each other color is
represented by a set bit in its matching plane; a pixel must not be set in
more than one plane. Encoders must enforce this rule. A streaming decoder is
not required to retain earlier planes to check it.

## 3. Plane record

Each plane record starts with a four-byte payload length followed by its
block-encoded payload:

| Offset within record |         Length | Content                                                |
| -------------------: | -------------: | ------------------------------------------------------ |
|                    0 |        4 bytes | Encoded payload length in bytes, excluding this header |
|                    4 | payload length | Block-encoded plane payload                            |

The payload must decode to exactly `planeSize` bytes. Its encoded length
determines where the next plane record begins. The last record must end at
the end of the file; trailing bytes are invalid.

### 3.1 Block encoding

The payload is a consecutive sequence of blocks. Blocks may cross row
boundaries but must not cross plane boundaries. An encoder may choose block
boundaries and raw or block encoding independently for each plane.

Each block starts with a control byte `ABCDEFGH`, where `A` is the most
significant bit. `AB` identifies the block type:

| `AB` | Type     | Data after control and any length bytes             |
| ---- | -------- | --------------------------------------------------- |
| `00` | Literal  | The declared number of literal bytes                |
| `01` | Repeat   | One byte, emitted the declared number of times      |
| `10` | Copy     | One repetition-count byte and the embedded template |
| `11` | Zero-Run | None; emit the declared number of `00` bytes        |

#### Literal, Repeat and Zero-Run length

For these three types, `DEFGH` starts the length as a five-bit unsigned value.
`C` selects whether additional length bytes follow:

- If `C = 0`, `DEFGH` is the complete length, from 0 to 31.
- If `C = 1`, at least one length byte follows. For each length byte, append
  its low seven bits to the current length, most significant group first:
  `length = length * 128 + (byte & 0x7F)`. The byte's high bit is `1` when
  another length byte follows and `0` for the final length byte.

The length is the actual byte count, without an implicit offset. Leading zero
groups are allowed. The declared encoded plane length bounds the number of
length bytes; an unterminated length is invalid.

A length of zero is valid and emits nothing. A zero-length Literal or
Zero-Run has no data bytes after its length; a zero-length Repeat still
requires its one value byte. An encoder normally emits nonempty blocks.

Examples (hexadecimal):

| Block         | Meaning                        |
| ------------- | ------------------------------ |
| `01 00`       | Literal: emit one `00` byte    |
| `45 FF`       | Repeat: emit five `FF` bytes   |
| `60 C0 00 FF` | Repeat: emit 8192 `FF` bytes   |
| `C5`          | Zero-Run: emit five `00` bytes |
| `E0 20`       | Zero-Run: emit 32 `00` bytes   |
| `E0 C0 00`    | Zero-Run: emit 8192 `00` bytes |

#### Copy

For a Copy block, `CDEFGH` is the template length, from 0 to 63. The next byte
is the repetition count, from 0 to 255, followed by exactly `template length`
template bytes. The decoder emits the whole embedded template in order, as
many times as the repetition count. The count is the total number of copies,
not the number of additional copies. A Copy block does not reference earlier
decoded data.

For example, `83 03 41 42 43` emits `ABCABCABC`. A maximum-sized block
contains 63 template bytes and emits `63 * 255 = 16065` bytes. A zero template
length or a zero repetition count is valid and emits no bytes, but the
repetition byte and any template bytes must still be consumed.

### 3.2 Block selection

The block encoder must consider the applicable block types (Literal, Repeat,
Copy and Zero-Run) and choose a compact sequence of blocks. It must not use a
less compact block type when a smaller block can emit the same bytes. For
example, it should use Zero-Run for zero bytes, Repeat for runs of one byte,
and Copy for repeated templates when those types produce smaller payloads than
Literal. Literal blocks are appropriate for data that has no smaller practical
block representation. Comparisons must include control, length, value,
repetition count and template bytes required by each candidate.

The encoder is not required to find the globally smallest block stream among
every possible partition when that search would be disproportionately
expensive. It should use an efficient, bounded strategy that seeks compact
output without spending excessive time for marginal size savings. The chosen
block payload must still satisfy all format and validation rules.

## 4. Overflow, streaming and validation

For Literal, Repeat and Zero-Run blocks, the declared length must not exceed
`planeSize`, and the block must not emit more than the bytes remaining in its
plane. The decoder must check the length while reading **each** group, before
multiplying or shifting. Reject an initial five-bit value greater than
`planeSize`. For each following seven-bit `digit`, reject if:

```text
length > floor(planeSize / 128)
or (length == floor(planeSize / 128) and digit > planeSize % 128)
```

Only after that check may the decoder compute
`length = length * 128 + digit`. A malicious length is therefore rejected
without integer overflow, even if more continuation bytes follow.

A decoder reads and validates the file header, then processes each plane
record in order and may pass decoded bytes directly to its consumer. It can
use a single decoder-owned buffer of at most **63 bytes** for Copy templates,
plus scalar byte values and counters; I/O-library internals are excluded. No
complete compressed payload, decoded plane or image is needed.

For each plane, the decoder must:

- consume exactly the declared encoded payload length;
- reject a truncated control, length, literal, repeat value or Copy template,
  including data that would extend past the encoded plane length;
- reject a block before emitting it if it would exceed the remaining decoded
  plane size;
- reject a payload that ends before producing exactly `planeSize` bytes;
- reject nonzero unused bits in the last decoded byte.

The decoder must also reject invalid header values, truncated headers or
payloads, missing plane records and trailing data. Size calculations and
counters must not overflow. Zero-length blocks still consume encoded bytes,
so they cannot make the decoder stall.

Validation does not require the decoder to undo bytes already passed to the
consumer. A consumer that requires an intact image before displaying it must
wait until the complete file has been validated before triggering a refresh.
The format defines no checksum; exact lengths alone do not detect every
possible corruption.

## 5. Complete file example

An 8 x 2 image with two externally defined colors. The first plane uses a
literal block; the second plane uses a zero-run block:

```text
45 50 44 32 02 00 08 00 02 02  # file header
00 00 00 03 02 FF 00           # first plane: literal FF 00
00 00 00 01 C2                 # second plane: zero-run of two bytes
```

Each decoded plane is two bytes long. The file is 22 bytes long.
