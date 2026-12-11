# Microsoft Visual C++ runtime (x64)

Copyright Microsoft Corporation. All rights reserved.

The DLLs recorded in `vc-runtime-manifest.json` are unmodified Microsoft-signed
redistributable code from the official Visual Studio `VC/Redist/MSVC` x64 CRT
directory on the GitHub Windows build runner. They are deployed alongside the
application, not extracted from a developer computer's Windows system directory.
The manifest records the source REDIST directory, file versions, signers and SHA-256.

These files are Microsoft proprietary redistributable code, not covered by the
open-source licenses of Vestige's other dependencies. Redistribution is subject
to the Microsoft Visual Studio license and its REDIST list:

- https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files
- https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution
- https://visualstudio.microsoft.com/license-terms/

Windows operating-system components (including UCRT) remain provided by the
supported operating system. This package targets Windows x64 and includes its
.NET runtime and Visual C++ CRT for application-local deployment.
