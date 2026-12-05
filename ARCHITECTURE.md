# LTRData.Cabinet architecture

The project provides managed, cross-platform access to single-cabinet archives. It is a reader, not a writer; current capabilities and limitations are listed in [README.md](README.md).

```text
seekable input -> cabinet parser -> folder and file metadata
                                -> folder stream / codec
                                -> forward-only entry stream
```

| Area | Responsibility |
| --- | --- |
| [CabinetArchive.cs](src/LTRData.Cabinet/CabinetArchive.cs) | Public archive API and lifetime. |
| [CabinetFile.cs](src/LTRData.Cabinet/CabinetFile.cs), [CabinetFolder.cs](src/LTRData.Cabinet/CabinetFolder.cs) | File and folder metadata. |
| [CabinetParser.cs](src/LTRData.Cabinet/Internal/CabinetParser.cs) | Container structure parsing. |
| [SeekableInput.cs](src/LTRData.Cabinet/Internal/SeekableInput.cs), [LittleEndianReader.cs](src/LTRData.Cabinet/Internal/LittleEndianReader.cs) | Input and binary read helpers. |
| [CabinetFolderStream.cs](src/LTRData.Cabinet/Internal/CabinetFolderStream.cs), [CabinetFileStream.cs](src/LTRData.Cabinet/Internal/CabinetFileStream.cs) | Logical folder decoding and entry ranges. |
| [LzxDecoder.cs](src/LTRData.Cabinet/Internal/LzxDecoder.cs), [LzxBitReader.cs](src/LTRData.Cabinet/Internal/LzxBitReader.cs), [LzxHuffmanDecoder.cs](src/LTRData.Cabinet/Internal/LzxHuffmanDecoder.cs) | LZX codec internals. |
| [Tests](tests/LTRData.Cabinet.Tests) | Archive and codec regression coverage. |

Cabinet files occupy logical ranges in folders; compressed data is not necessarily independently decodable per file or block. Keep container validation separate from codec logic, and preserve the history required by the compression format. Decode only within validated limits and expose the requested entry range. The owning archive must remain open while entry streams are used; entry streams are forward-only.

Current capabilities: uncompressed, MSZIP and LZX folder data. Quantum compression and spanning multiple cabinets are unsupported. Do not expose unsupported variants as working or generalize an implementation without test evidence. The public API is still early in development. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for provenance and [BUILD.md](BUILD.md) for tests.
