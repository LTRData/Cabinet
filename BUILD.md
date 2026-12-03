# Building and testing LTRData.Cabinet

Use Git and a .NET SDK that supports all current project targets. The [library project](src/LTRData.Cabinet/LTRData.Cabinet.csproj) targets .NET Standard 2.0/2.1, .NET Framework 4.8 and .NET 8/9/10. Use the .NET 10 SDK (or a compatible later SDK) for the full build and the .NET 8 runtime for tests. The .NET Framework target may require appropriate reference assemblies/Windows build tools. [Directory.Build.props](Directory.Build.props) enables nullable analysis, deterministic builds and warnings as errors.

From the root:

```sh
dotnet build src/LTRData.Cabinet/LTRData.Cabinet.csproj -c Release
dotnet test tests/LTRData.Cabinet.Tests/LTRData.Cabinet.Tests.csproj -c Release -f net8.0
```

Use a test filter for focused codec or parser regressions, followed by the full suite. [CI](.github/workflows/build.yml) declares Ubuntu tests and a Windows all-target build, but currently specifies an 8.0 SDK; this is older than the highest declared target. Use a sufficiently recent SDK locally; a workflow correction is outside this documentation change.

## Fixtures and verification

Prefer small independently generated cabinets or documented test vectors covering uncompressed, MSZIP and LZX data. Include truncated, corrupt and unsupported input cases, folder/block boundaries and stream lifetime behavior. Record tool/version and licensing for fixture generation. Tests must not require private archives. Compare output to independent extraction where practical.

Release builds generate NuGet packages according to the project properties (including `LocalNuGetPath` when set). Build/test locally without publishing; do not change signing or distribution policy as part of ordinary fixes. Report SDK, host, target, commands and any limitations.
