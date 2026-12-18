# LTRData.Cabinet

Managed, cross-platform reading of Microsoft Cabinet (`.cab`) archives and
InstallShield cabinet sets (`data1.cab`, `data1.hdr`).

The library is an independent implementation of the Cabinet format for .NET.
The initial implementation is focused
on reading single-cabinet archives with uncompressed, MSZIP, and LZX folders.

```csharp
using var input = File.OpenRead("archive.cab");
using var cabinet = CabinetArchive.Open(input);

CabinetFile file = cabinet.Files.First(file => file.Name == "example.txt");
using Stream contents = file.Open();
contents.CopyTo(Console.OpenStandardOutput());
```

Entry streams are forward-only. The owning `CabinetArchive` must remain open
for the lifetime of every entry stream.

### InstallShield cabinets

InstallShield uses the same file extension for an unrelated format. Such sets
are read with `InstallShieldCabinet`:

```csharp
using var cabinet = InstallShieldCabinet.Open("data1.cab");

foreach (InstallShieldFile file in cabinet.Files.Where(file => file.IsValid && !file.IsExternal))
{
    using Stream contents = file.Open();
    // file.FullName is untrusted. Validate it before using it as a path.
}
```

Other files in the set are found in the same directory. Use the overload with a
callback when they are somewhere else, for example on different disks or inside
a disk image. Files with `IsExternal` set are listed in the set but distributed
as separate files, so they cannot be opened through it.

### Detecting the format

`CabinetFormatDetector.Detect` identifies the format from the first four bytes
of a file, stream or buffer. `TryOpen` returns false instead of throwing an
exception when data is in another format, damaged or not supported:

```csharp
switch (CabinetFormatDetector.Detect(path))
{
    case CabinetFormat.Microsoft: // CabinetArchive
    case CabinetFormat.InstallShield: // InstallShieldCabinet
}

if (InstallShieldCabinet.TryOpen(path, out InstallShieldCabinet? cabinet))
{
    using (cabinet) { /* ... */ }
}
```

Both only look at headers. Opening or reading an individual file can still fail,
for example because of damaged data or a missing volume.

## Status

Early development. The public API is not yet stable. Uncompressed, MSZIP, and
LZX folder data can be read. Quantum compression and multi-cabinet spanning
are not supported.

InstallShield cabinets from version 5 and later can be read, including sets with
several volumes. See the [format description](docs/InstallShield-format.md) for
details and for variants that have not been verified with real files.

## License

MIT

## Developer documentation

- [Build and test instructions](BUILD.md)
- [Architecture](ARCHITECTURE.md)
- [Contributing](CONTRIBUTING.md)
- [AI coding agent instructions](AGENTS.md)
