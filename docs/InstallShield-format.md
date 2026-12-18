# InstallShield cabinet format

InstallShield cabinet sets (`data1.hdr`, `data1.cab`, `data2.cab`, ...) share the `.cab` extension with Microsoft Cabinet but are an unrelated container. There is no public specification. This document describes what the reader in this repository relies on.

The starting point was [unshield](https://github.com/twogood/unshield) (revision `6f14d7a7a8273ba0fffb21bfd4d0c3736c4eb9ce`). The layout was then checked against 82 sets in 13 format versions, from InstallShield 5 to 21, by decoding every file and comparing its size and, where stored, its MD5 hash. Those sets are not redistributable. Points that the samples did not cover are listed under [Unverified](#unverified).

All integers are little-endian and structures are unaligned.

## Files in a set

The file list is in `<name>1.hdr` if that file exists, otherwise in `<name>1.cab`. File data is in `<name>1.cab`, `<name>2.cab` and so on. On multi-disk media the volumes can be in different directories.

## Common header

Every file starts with these 20 bytes:

| Offset | Size | Field |
| --- | --- | --- |
| 0x00 | 4 | Signature `ISc(` |
| 0x04 | 4 | Version |
| 0x08 | 4 | Volume information, not used |
| 0x0C | 4 | Descriptor offset |
| 0x10 | 4 | Descriptor size, zero if the file has no file list |

The high byte of the version selects how the major version is stored:

| High byte | Major version | Seen |
| --- | --- | --- |
| 1 | Bits 12 to 15 | `01000004` (0, an early version 5), `01005100`, `01005201`, `0100600C`, `01007000`, `01009500` |
| 2 or 4 | Low 16 bits divided by 100 | `020004B0`, `02000578`, `020005DC`, `02000640`, `04000708`, `0400076C`, `04000834` |

## Volume header

Follows the common header in `.cab` files. It has a data offset, the index of the first and last file in the volume, and the offset, expanded size and stored size of the parts of those two files in this volume.

| Field | Major version 5 and lower | 6 and higher |
| --- | --- | --- |
| Data offset | 0x14, 4 bytes, then 4 unknown | 0x14, 8 bytes |
| First and last file index | 0x1C, 2 x 4 bytes | 0x1C, 2 x 4 bytes |
| First file: offset, expanded, stored | 0x24, 3 x 4 bytes | 0x24, 3 x 8 bytes |
| Last file: offset, expanded, stored | 0x30, 3 x 4 bytes | 0x3C, 3 x 8 bytes |

The last file fields are zero when that file does not continue in the next volume. The expanded size is that of the whole file, not of the part.

## Descriptor

Offsets are relative to the descriptor.

| Offset | Size | Field |
| --- | --- | --- |
| 0x0C | 4 | File table offset |
| 0x1C | 4 | Directory count |
| 0x28 | 4 | File count |
| 0x2C | 4 | Offset of file records from the file table, version 6 and higher |
| 0x3E | 71 x 4 | Heads of file group lists, zero if empty |

The file table starts with one 4-byte name offset per directory. Up to version 5 it is followed by one 4-byte record offset per file. These offsets, and name offsets in file records, are relative to the file table.

A file group list node has a name offset, a group offset and the next node offset, 4 bytes each, relative to the descriptor. A group starts with its name offset. The first and last file index follow at 0x4C up to version 5 and at 0x16 in later versions.

Strings are null terminated: 8-bit up to version 16 and UTF-16 from version 17.

## File records

| Field | Version 5 and lower | 6 and higher |
| --- | --- | --- |
| Record size | 0x2A, or 0x3A from 5.2 | 0x57 |
| Flags | 0x08, 2 bytes | 0x00, 2 bytes |
| Expanded size | 0x0A, 4 bytes | 0x02, 8 bytes |
| Stored size | 0x0E, 4 bytes | 0x0A, 8 bytes |
| Data offset in the volume | 0x26, 4 bytes | 0x12, 8 bytes |
| MD5 of the expanded data | 0x2A, 16 bytes, **from 5.2 only** | 0x1A, 16 bytes |
| Name offset | 0x00, 4 bytes | 0x3A, 4 bytes |
| Directory index | 0x04, 2 bytes | 0x3E, 2 bytes |
| Attributes | 0x12, 4 bytes | 0x40, 4 bytes |
| DOS date and time | 0x16, 2 x 2 bytes | 0x44, 2 x 2 bytes |
| Previous and next link | None | 0x4C, 2 x 4 bytes |
| Link flags | None | 0x54, 1 byte |
| Volume | None, found through the volume headers | 0x55, 2 bytes |

Flags: 1 split across volumes, 2 obfuscated, 4 compressed, 8 invalid (an unused slot).

- A data offset of zero means that the file is external: it is listed, but distributed as a separate file.
- Link flag 1 means that the data is that of the identical file given by the previous link.
- File and directory names are not safe paths. The samples include a directory named `http://www.installengine.com/engine/`.

## File data

Uncompressed files are stored as they are. Compressed files are a sequence of chunks, each with a 2-byte size followed by a complete raw DEFLATE stream (RFC 1951). Chunks do not share history. The stored size includes the chunk sizes. Chunks in the samples expand to at most 32 KiB. The reader accepts up to 64 KiB.

A split file continues with the first file part in the next volume. Parts can end anywhere, also inside a chunk size.

Obfuscated byte number `n` of the stored data is decoded as `ror8(b ^ 0xD5, 2) - (n mod 71)`.

## Unverified

These are implemented from the description in unshield or by analogy, and only have synthetic tests:

- Obfuscated files.
- Files split across volumes in version 6 and higher, and split files that are not compressed.

Not supported:

- An early version 5 variant where chunks have no size but end with `00 00 FF FF`. No sample was available. It is reported as an invalid chunk.
- Components, and InstallShield 3 `.Z` archives, which are a different format.
