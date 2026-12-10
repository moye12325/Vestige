# RAW dependency source and license provenance

Verified 2026-12-10. This record documents the shipped NuGet component and its publisher-declared source; it does not claim a byte-for-byte rebuild.

## Package and assembly

- Official package: https://api.nuget.org/v3-flatcontainer/hurlbertvisionlab.librawwrapper/1.0.2.3/hurlbertvisionlab.librawwrapper.1.0.2.3.nupkg
- Package size: 3083727 bytes.
- Package SHA-256: `d455062fe53b6b29e2ee0f0f5e0bd425e1a09b259e47638a2bd13aac0fff0555`.
- A fresh official download matched the installed package. The installed NuGet SHA-512 record also matched.
- The package `.nuspec` declares version 1.0.2.3, `libraw 202502 snapshot`, and repository commit `b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b`.
- Shipped assembly: `lib/net6.0-windows7.0/HurlbertVisionLab.LibRawWrapperCore.dll`, 1553920 bytes, SHA-256 `86eaff64fc3dd8dd04d1f9a0a8586d1f9f5a9c68a0191eebad649a9572ad23df`.
- The current Release build output assembly matched this package entry exactly; Vestige consumes the unmodified NuGet assembly.
- The accompanying package PDB contains matching source digest bytes for all 43 wrapper `.cpp`/`.h` files in the fixed tree and seven LibRaw public headers. Checks considered original bytes and LF/CRLF forms. This corroborates the publisher metadata; it is not a reconstruction of the native static library build.

## Fixed build/source relationship

- Wrapper README: https://github.com/hurlbertvisionlab/LibRawWrapper/blob/b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b/README.md
- Wrapper build: https://github.com/hurlbertvisionlab/LibRawWrapper/blob/b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b/LibRawWrapper/LibRawWrapperCore.vcxproj
- Submodule tree entry: https://api.github.com/repos/hurlbertvisionlab/LibRawWrapper/git/trees/b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b?recursive=1
- LibRaw build: https://github.com/hurlbertvisionlab/LibRaw/blob/c19130683f560c4001c26c97af5d9052481b7423/buildfiles/libraw.vcxproj

The wrapper Core project targets net6.0, uses MSVC v143, and references `../LibRaw/buildfiles/libraw.vcxproj`. The submodule is the HurlbertVisionLab fork at `c19130683f560c4001c26c97af5d9052481b7423`; its project produces a static library. Its checked-in Release configuration uses the DLL C++ runtime and does not enable `USE_DNGSDK`, `USE_GPRSDK`, or external JPEG/JPEG-XL/RawSpeed libraries. The Adobe snippets attributed in LibRaw COPYRIGHT are separate from enabling the optional whole Adobe DNG SDK integration.

The repository's checked-in packaging `.nuspec` still has older 1.0.2.2/0.21.1 metadata. The actual 1.0.2.3 package `.nuspec` supplies the released version/commit mapping; the old template is not treated as the installed package manifest. Fixed build/source files, package metadata and PDB evidence support this mapping without asserting reproducible binary identity from a local rebuild.

The exact two codeload archives and their checksums are recorded in the distributed `third-party-sources/third-party-sources.json` (repository original: `tools/third-party-sources.json`). The wrapper archive excludes the submodule, so the LibRaw archive is also shipped. Preserve its fork modifications and original source notices.

## Adobe DNG SDK 1.4 MIT permission

Primary Adobe download: https://download.adobe.com/pub/adobe/dng/dng_sdk_1_4.zip

Downloaded archive size: 136512094 bytes; SHA-256:
`4c850e576ba6acdcb63085c806476bc092adfcc126bb6bbc172ad6e4499331fa`.

Original member:
`dng_sdk_1_4/dng_sdk/documents/doxygen/permissions.dox`

Member SHA-256:
`2514fb84c7c0ae7daa59084bf405ab2a64c5347ed66f8eb9633e912b95aa2417`.

`Adobe-DNG-permissions.dox` is that member copied without byte changes. `Adobe-DNG-NOTICE.txt` is its complete verbatim MIT copyright, permission, condition and disclaimer block, with normalized LF line endings. The 2005 Adobe attribution and MIT designation match the fixed LibRaw COPYRIGHT. These files close the previously missing Adobe notice; the full Adobe SDK is not shipped or enabled by this build project.

## Distribution contents

Keep `THIRD-PARTY-NOTICES.md`, the complete `third-party-licenses/` directory, both fixed source archives and their JSON manifest in the binary ZIP. The CDDL election covers LibRaw; wrapper MIT, DCB/FBDD, X3F and Adobe notices remain applicable. .NET Runtime license files and third-party notices are explicitly copied under `third-party-licenses/Microsoft.NETCore.App.Runtime.win-x64/` and `third-party-licenses/Microsoft.WindowsDesktop.App.Runtime.win-x64/`; distribution does not rely on publish output carrying them automatically. No additional source-offer procedure or full-SBOM project is required by this distribution arrangement.
