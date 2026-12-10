# Third-party notices / 第三方组件声明

本声明适用于随 Vestige Windows x64 分发的组件。各组件保留原有版权和许可；这些许可不授予 Vestige 自身代码任何许可证。

## 组件、版权与许可

| 组件 | 版本／版权 | 许可文件 |
| --- | --- | --- |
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

RAW 组件需要官方 [Microsoft Visual C++ v14 Redistributable（x64）](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)，版本不低于其构建工具集；不从开发机系统目录复制 DLL。便携包中的 .NET 运行时及其自带许可／第三方通知保持原样。
