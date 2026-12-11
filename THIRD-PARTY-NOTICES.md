# Third-party notices / 第三方组件声明

本声明适用于随 Vestige Windows x64 分发的 .NET 运行时、SQLite 数据库依赖、Visual C++ CRT 和 RAW 组件。各组件保留原有版权和许可；这些许可不授予 Vestige 自身代码任何许可证。许可原文和第三方通知显式保存在仓库的 `third-party-licenses/`，不依赖 publish 输出自动携带这些文本。

## 组件、版权与许可

| 组件 | 版本／版权 | 许可文件 |
| --- | --- | --- |
| Microsoft .NET Core runtime (`Microsoft.NETCore.App.Runtime.win-x64`) | 10.0.15；.NET Foundation and Contributors | [LICENSE.TXT](third-party-licenses/Microsoft/Microsoft.NETCore.App.LICENSE.TXT)；[THIRD-PARTY-NOTICES.TXT](third-party-licenses/Microsoft/Microsoft.NETCore.App.THIRD-PARTY-NOTICES.TXT) |
| Microsoft Windows Desktop runtime (`Microsoft.WindowsDesktop.App.Runtime.win-x64`) | 10.0.15；.NET Foundation and Contributors | [LICENSE](third-party-licenses/Microsoft/Microsoft.WindowsDesktop.App.LICENSE) |
| Microsoft Visual C++ CRT (x64) | Microsoft Corporation；实际版本／SHA-256／签名见包内 `vc-runtime-manifest.json` | Microsoft 专有可再发行代码，来源及使用条款见 [CRT 声明](third-party-licenses/Microsoft.VC.CRT/NOTICE.md) |
| Microsoft.Data.Sqlite / Microsoft.Data.Sqlite.Core | 10.0.15；Microsoft Corporation | [MIT](third-party-licenses/Microsoft.Data.Sqlite/LICENSE.txt) |
| SQLitePCLRaw bundle/core/native/provider packages | 2.1.13；SourceGear, LLC；其包声明 Apache-2.0 | [Apache-2.0](third-party-licenses/SQLitePCLRaw/LICENSE.TXT)；[NOTICE](third-party-licenses/SQLitePCLRaw/NOTICE.TXT)；NOTICE 同时保留 SQLite 及其他上游声明 |
| HurlbertVisionLab.LibRawWrapper | NuGet 1.0.2.3；MIT 原文：Copyright (c) 2021 hurlbertvisionlab；包另列 Copyright © 2021-2025 Jan Kučera | [MIT](third-party-licenses/HurlbertVisionLab.LibRawWrapper/LICENSE.txt) |
| 内含 LibRaw | libraw 202502 snapshot；Copyright (C) 2008-2024 LibRaw LLC | 上游提供 LGPL 2.1 / CDDL 1.0 二选一；本次选择 **[CDDL 1.0](third-party-licenses/LibRaw/LICENSE.CDDL)**。另保留 [LGPL 原文](third-party-licenses/LibRaw/LICENSE.LGPL)和[完整版权汇总](third-party-licenses/LibRaw/COPYRIGHT) |
| LibRaw 中 dcraw 来源代码 | Copyright 1997-2018 Dave Coffin；LibRaw COPYRIGHT 说明未采用 dcraw RESTRICTED 代码 | 见 LibRaw 版权汇总及对应源文件通知 |
| DCB demosaic / FBDD denoise | Copyright (C) 2010 Jacek Gozdz | [BSD-like 3-clause 原始通知](third-party-licenses/LibRaw/DCB-FBDD-NOTICE.txt) |
| X3F library | Copyright (c) 2010 Roland Karlsson | [BSD-style 原始通知](third-party-licenses/LibRaw/X3F-NOTICE.txt) |
| LibRaw 中 Adobe DNG SDK 1.4 片段 | Copyright (c) 2005 Adobe Systems Incorporated | [完整 MIT 通知](third-party-licenses/LibRaw/Adobe-DNG-NOTICE.txt)；[Adobe 官方 SDK 中的原始许可文档](third-party-licenses/LibRaw/Adobe-DNG-permissions.dox) |

LibRaw 的其他源文件版权与贡献者通知保留在对应源码中。许可原文中的免责声明继续适用。便携包随附 .NET/WPF 运行时的 Microsoft 许可和第三方通知，见 `third-party-licenses/Microsoft/`。

## 静态链接与许可选择

[wrapper 固定版本 README](https://github.com/hurlbertvisionlab/LibRawWrapper/blob/b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b/README.md)说明其静态链接 LibRaw，wrapper 自身为 MIT，LibRaw 及该 fork 的修改提供 LGPL 2.1 / CDDL 1.0 选择。**NuGet 包的 MIT 字段不覆盖内含 LibRaw。**

本次 LibRaw 覆盖部分按 CDDL 1.0 分发。按其 §§3.1、3.3、3.5、3.6，随包提供对应源码、CDDL 原文、版权及贡献者通知，并告知源码获取方式；wrapper、BSD 和 Adobe MIT 通知同时保留。CDDL 允许与其他代码组成 Larger Work，不将其许可自动扩展为 Vestige 全部代码的许可。若将来修改 LibRaw 覆盖文件，应保留原通知、标注修改贡献者并提供修改后的对应源码。

本次不采用 LGPL 静态链接分发路径，不以源码归档代替 LGPL §6 在该路径下的适用要求。

## 对应源码获取

Windows 便携包的 `third-party-sources/` 包含以下两份完整固定源码归档及 `third-party-sources.json`。wrapper 自动源码归档不含 LibRaw 子模块，因此两份均提供。无需另行请求或支付费用即可从包中取得源码；也可按下列固定 URL 获取。

| 随包文件 | 固定提交 | 字节数 | SHA-256 |
| --- | --- | ---: | --- |
| `LibRawWrapper-b9493d2.tar.gz` | `b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b` | 47245 | `a6a9ecc9439172386785cc235cfaf43b5b4f1644d5ab3cba44795d83312b058d` |
| `LibRaw-c191306.tar.gz` | `c19130683f560c4001c26c97af5d9052481b7423` | 599180 | `05a9a93a1cc73a8366e02cc933e8a50adae7d69b1e4d97b813ab37038fcc14d1` |

- [wrapper 固定源码下载](https://codeload.github.com/hurlbertvisionlab/LibRawWrapper/tar.gz/b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b)
- [实际 LibRaw fork 固定源码下载](https://codeload.github.com/hurlbertvisionlab/LibRaw/tar.gz/c19130683f560c4001c26c97af5d9052481b7423)
- [wrapper 源仓库](https://github.com/hurlbertvisionlab/LibRawWrapper)、[对应 LibRaw fork](https://github.com/hurlbertvisionlab/LibRaw/tree/c19130683f560c4001c26c97af5d9052481b7423)
- [LibRaw 官方上游](https://github.com/LibRaw/LibRaw)、[官方网站](https://www.libraw.org/)。本包源码以实际 fork 提交为准。

解压 wrapper 归档后，将 LibRaw 归档的内容放入其 `LibRaw/` 子目录；或执行以下命令取得完整工作树：

```powershell
git clone --no-checkout https://github.com/hurlbertvisionlab/LibRawWrapper.git LibRawWrapper-source
git -C LibRawWrapper-source checkout --detach b9493d2f69dba1e861b85fd0c20dfcb0f3445d8b
git -C LibRawWrapper-source submodule update --init --recursive
```

构建方式见固定 README：Visual Studio 2022、MSVC v143、C++/CLI x64 工具。包／源码映射、构建项目和 Adobe 许可的一手证据见 [来源核验记录](third-party-licenses/LibRaw/SOURCE-PROVENANCE.md)。

## 运行时

RAW 组件需要官方 [Microsoft Visual C++ v14 Redistributable（x64）](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)，版本不低于其构建工具集；不从开发机系统目录复制 DLL。便携包中的 .NET 运行时许可和第三方通知来自仓库中显式保存的 `third-party-licenses/Microsoft/` 原文，并由 publish 内容规则复制到包内。

Microsoft.Data.Sqlite 10.0.15 和其实际解析的 SQLitePCLRaw 2.1.13 依赖均已在上表列出。Microsoft.Data.Sqlite 的 MIT 原文来源于其仓库固定提交的 [上游许可文件](https://github.com/dotnet/dotnet/blob/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7/src/efcore/LICENSE.txt)；SQLitePCLRaw 的 Apache-2.0 与 NOTICE 原文来源于其 2.1.x 上游固定提交 [LICENSE.TXT](https://github.com/ericsink/SQLitePCL.raw/blob/ca835d21508bff43121c65081035840ac5006c4c/LICENSE.TXT) 和 [NOTICE.TXT](https://github.com/ericsink/SQLitePCL.raw/blob/ca835d21508bff43121c65081035840ac5006c4c/NOTICE.TXT)。

## preview.4 的 Visual C++ 应用目录分发

preview.4 将官方 Visual Studio `VC/Redist/MSVC/<version>/x64/Microsoft.VC*.CRT` 中未修改、Microsoft 签名的 CRT DLL 与程序一并分发；不从开发机 Windows 系统目录复制。构建检查每个文件的签名、x64 架构与哈希，生成 `vc-runtime-manifest.json`，并验证程序实际加载应用目录中的 CRT、.NET、LibRaw 与 SQLite。分发条件及官方 REDIST 清单见 [Microsoft CRT 声明](third-party-licenses/Microsoft.VC.CRT/NOTICE.md)。preview.3 及之前未携带这些 CRT，仍需另行安装运行库；preview.4 便携包无需此安装步骤。
