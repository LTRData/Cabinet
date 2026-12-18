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
| [CabinetFormatDetector.cs](src/LTRData.Cabinet/CabinetFormatDetector.cs) | Format detection by signature. |
| [CabinetFile.cs](src/LTRData.Cabinet/CabinetFile.cs), [CabinetFolder.cs](src/LTRData.Cabinet/CabinetFolder.cs) | File and folder metadata. |
| [CabinetParser.cs](src/LTRData.Cabinet/Internal/CabinetParser.cs) | Container structure parsing. |
| [SeekableInput.cs](src/LTRData.Cabinet/Internal/SeekableInput.cs), [LittleEndianReader.cs](src/LTRData.Cabinet/Internal/LittleEndianReader.cs) | Input and binary read helpers. |
| [CabinetFolderStream.cs](src/LTRData.Cabinet/Internal/CabinetFolderStream.cs), [CabinetFileStream.cs](src/LTRData.Cabinet/Internal/CabinetFileStream.cs) | Logical folder decoding and entry ranges. |
| [LzxDecoder.cs](src/LTRData.Cabinet/Internal/LzxDecoder.cs), [LzxBitReader.cs](src/LTRData.Cabinet/Internal/LzxBitReader.cs), [LzxHuffmanDecoder.cs](src/LTRData.Cabinet/Internal/LzxHuffmanDecoder.cs) | LZX codec internals. |
| [InstallShieldCabinet.cs](src/LTRData.Cabinet/InstallShieldCabinet.cs), [InstallShieldFile.cs](src/LTRData.Cabinet/InstallShieldFile.cs) | Public API for InstallShield cabinet sets. |
| [InstallShieldParser.cs](src/LTRData.Cabinet/Internal/InstallShieldParser.cs) | InstallShield header and file list parsing. |
| [InstallShieldVolumeSet.cs](src/LTRData.Cabinet/Internal/InstallShieldVolumeSet.cs) | Opening of volumes on demand and location of file parts. |
| [InstallShieldDataStream.cs](src/LTRData.Cabinet/Internal/InstallShieldDataStream.cs), [InstallShieldFileStream.cs](src/LTRData.Cabinet/Internal/InstallShieldFileStream.cs) | Stored data across volumes, and chunk decoding with length and hash checks. |
| [Tests](tests/LTRData.Cabinet.Tests) | Archive and codec regression coverage. |

Cabinet files occupy logical ranges in folders; compressed data is not necessarily independently decodable per file or block. Keep container validation separate from codec logic, and preserve the history required by the compression format. Decode only within validated limits and expose the requested entry range. The owning archive must remain open while entry streams are used; entry streams are forward-only.

InstallShield cabinets are an unrelated, undocumented format with a separate public type, because a set consists of several files and has no folders. Keep the two readers apart. The [format description](docs/InstallShield-format.md) states what has been verified with real files; update it together with the parser.

Current capabilities: InstallShield cabinet sets from version 5, and in Microsoft Cabinet files uncompressed, MSZIP and LZX folder data. Quantum compression and spanning multiple cabinets are unsupported. Do not expose unsupported variants as working or generalize an implementation without test evidence. The public API is still early in development. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for provenance and [BUILD.md](BUILD.md) for tests.
