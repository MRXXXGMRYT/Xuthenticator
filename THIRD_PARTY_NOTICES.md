# Third-party notices

Xuthenticator is built with open-source software. Their licenses are reproduced or
referenced below. Full license texts for bundled components are also available from
the projects linked here.

## Runtime libraries

| Component | Version | License | Project |
| --- | --- | --- | --- |
| Konscious.Security.Cryptography.Argon2 | 1.3.1 | MIT | https://github.com/kmaragon/Konscious.Security.Cryptography |
| PdfPig | 0.1.16 | Apache-2.0 | https://github.com/UglyToad/PdfPig |
| QRCoder | 1.9.0 | MIT | https://github.com/codebude/QRCoder |
| ZXing.Net | 0.16.11 | Apache-2.0 | https://github.com/micjahn/ZXing.Net |
| ZXing.Net.Bindings.Windows.Compatibility | 0.16.17 | Apache-2.0 | https://github.com/micjahn/ZXing.Net |
| .NET runtime and Windows Desktop runtime | 11 | MIT | https://github.com/dotnet/runtime |

## Fonts (embedded in the application)

| Component | License | Project | License file |
| --- | --- | --- | --- |
| Inter | SIL Open Font License 1.1 | https://github.com/rsms/inter | `src/Xuthenticator.App/Assets/Fonts/Inter-LICENSE.txt` |
| JetBrains Mono | SIL Open Font License 1.1 | https://github.com/JetBrains/JetBrainsMono | `src/Xuthenticator.App/Assets/Fonts/JetBrainsMono-OFL.txt` |

## Icons

| Component | License | Project |
| --- | --- | --- |
| Lucide | ISC License | https://lucide.dev |
| Simple Icons | CC0 1.0 Universal | https://simpleicons.org |

Selected Lucide SVG icons are converted to geometry path data and embedded in the
application (`src/Xuthenticator.App/Controls/IconData.cs`). Xuthenticator is not
affiliated with or endorsed by Lucide.

Built-in service logo shapes and brand colors are taken from the Simple Icons
project (`src/Xuthenticator.Core/Icons/IconCatalog.cs`), which is released under
CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/). All product names,
logos and brands are the property of their respective owners and are used only to
identify the corresponding services; their inclusion does not imply any
affiliation with or endorsement by those owners.

## Build tools (not redistributed as libraries)

| Component | License | Project |
| --- | --- | --- |
| Inno Setup | Inno Setup License (BSD-style) | https://jrsoftware.org/isinfo.php |

The Windows installer (`Xuthenticator-Setup-*.exe`) is compiled with Inno Setup.

## Test-only dependencies

The test project additionally uses xUnit, Microsoft.NET.Test.Sdk and coverlet
(all MIT / Apache-2.0 licensed); they are not part of the shipped application.

## License texts

### MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

### ISC License (Lucide)

Permission to use, copy, modify, and/or distribute this software for any purpose
with or without fee is hereby granted, provided that the above copyright notice
and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS
OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER
TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF
THIS SOFTWARE.

### Apache License 2.0

PdfPig, ZXing.Net and ZXing.Net.Bindings.Windows.Compatibility are licensed under
the Apache License, Version 2.0: https://www.apache.org/licenses/LICENSE-2.0

### SIL Open Font License 1.1

Inter and JetBrains Mono are licensed under the SIL Open Font License, Version 1.1.
The full license texts are bundled next to the font files in
`src/Xuthenticator.App/Assets/Fonts/`.
