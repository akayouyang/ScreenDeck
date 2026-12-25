# Third-party notices

ScreenDeck's MIT grant covers original work only.

- [nomi-san/parsec-vdd](https://github.com/nomi-san/parsec-vdd/tree/57a0c0d83e7506d0f52bf9865f2e756cd6401eb1) © 2023 Nguyen Duy. The repository MIT file is preserved in third_party/parsec-vdd/LICENSE. The specific core header has its own two-clause BSD terms. Keep its complete copyright, conditions and disclaimer (third_party/parsec-vdd/parsec-vdd.h, opening comment) with source and binary distributions. Local edits handle allocation, bounds, successful-open cleanup, initial I/O failures and cancellation/draining. No driver is included.
- Serilog 4.3.0 and Serilog.Sinks.File 7.0.0 are Apache-2.0. Include applicable notices and [license](https://www.apache.org/licenses/LICENSE-2.0) in binary packages.
- Test dependencies only (versions pinned in tests/ScreenDeck.Tests/packages.lock.json). xUnit v2, abstractions, analyzers and Visual Studio runner use Apache-2.0. Microsoft.NET.Test.Sdk, Microsoft.CodeCoverage, TestPlatform, System.Reflection.Metadata and Newtonsoft.Json use MIT. NuGet license metadata or upstream license links were checked.
- Sunshine (GPL-3.0) and libdisplaydevice (MIT, © 2024 LizardByte) were inspected externally. No Sunshine code is linked or bundled. The UUID predictor is an independent C# implementation of the documented byte sequence. The libdisplaydevice MIT text is retained in third_party/libdisplaydevice-LICENSE.
- Build tools are external. MinGW-w64 and GCC runtime libraries have their own notices and GCC Runtime Library Exception where applicable. Review exact compiler runtime distribution terms before shipping binaries. Parsec VDD, Sunshine and Moonlight must be obtained separately.
