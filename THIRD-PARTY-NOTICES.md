# Third-party notices

The CAB test fixtures embedded as Base64 strings in
`tests/LTRData.Cabinet.Tests/CabinetArchiveTests.cs` are derived from the
[libarchive test suite](https://github.com/libarchive/libarchive/tree/ee079b86fbd3817c53fe245bea4effaaaf1d97f7/libarchive/test):

- `test_read_format_cab_3.cab`, copyright (c) 2010 Michihiro NAKAJIMA.
- `test_read_format_cab_lzx_e8.cab` and
  `test_read_format_cab_lzx_16bit.cab`, copyright (c) 2026 Tobias Stoeckmann.
- `test_read_format_cab_lzx_literal_control.cab` and
  `test_read_format_cab_lzx_invalid_history.cab`, contributed to libarchive
  by Malachi Moody.

These fixtures are distributed under the following BSD 2-Clause license:

> Redistribution and use in source and binary forms, with or without
> modification, are permitted provided that the following conditions are met:
>
> 1. Redistributions of source code must retain the above copyright notice,
>    this list of conditions and the following disclaimer.
> 2. Redistributions in binary form must reproduce the above copyright notice,
>    this list of conditions and the following disclaimer in the documentation
>    and/or other materials provided with the distribution.
>
> THIS SOFTWARE IS PROVIDED BY THE AUTHOR(S) “AS IS” AND ANY EXPRESS OR IMPLIED
> WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
> MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO
> EVENT SHALL THE AUTHOR(S) BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
> SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
> PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS;
> OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
> WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR
> OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED
> OF THE POSSIBILITY OF SUCH DAMAGE.

## InstallShield cabinet format

The InstallShield cabinet reader is an independent implementation. Knowledge of
the undocumented format comes from [unshield](https://github.com/twogood/unshield),
copyright (c) 2003 David Eriksson, distributed under the MIT license. The expected
data in the obfuscation test was generated with unshield. No unshield source code
is included.
