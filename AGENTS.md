# LTRData.Cabinet agent instructions

Read [ARCHITECTURE.md](ARCHITECTURE.md), [BUILD.md](BUILD.md) and [CONTRIBUTING.md](CONTRIBUTING.md). This is an early-development managed Cabinet reader; see [README.md](README.md) for actual supported capabilities.

- Consult the Microsoft Cabinet format specification and applicable codec specifications (including MSZIP and LZX) before implementing or changing binary or compression behavior. Cite revision/sections and compare the completed code to those requirements independently. Other implementations are useful for interoperability, not substitutes for specifications.
- Treat all archive bytes as untrusted. Validate offsets, lengths, counts, bitstream boundaries, arithmetic and history/window references before use. Bound memory and work by validated format constraints; reject malformed or unsupported features explicitly.
- Keep container parsing, folder decoding and entry-stream behavior separate. Preserve compression history across blocks where required, exact output lengths and stream ownership. Entry streams are forward-only; the archive must remain open.
- Prefer one coherent implementation of each codec. Explain compatibility variants rather than silently accepting invalid data. Retain provenance and notices for any reused code or fixtures.
- Preserve supported frameworks and nullable/checked contracts. The API is not yet stable, but explain API changes and keep unrelated refactoring out.
- Add independent fixtures, malformed-input tests and codec boundary regressions. Report actual tests and limitations; do not change signing, package publishing or merge PRs without authorization.
