<div align="center">

<img src="src/Vestige/Assets/Vestige.png" alt="Vestige Logo" width="88" height="88" />

# Vestige

**从相机到成片，拍完就能分享。**

Windows x64 本地摄影工作流 · 导入、选片、调色、装裱

**简体中文** | [English](README.en.md)

**[产品官网](https://moye12325.github.io/Vestige/) · [下载 Windows x64 版](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9) · [使用手册](docs/使用手册.md)**

[![Release](https://img.shields.io/badge/release-v0.1.0--preview.9-315FA1?style=flat-square)](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9)
[![Windows CI](https://img.shields.io/github/actions/workflow/status/moye12325/Vestige/windows.yml?branch=main&label=Windows%20CI&style=flat-square)](https://github.com/moye12325/Vestige/actions/workflows/windows.yml)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D6?style=flat-square)](docs/releases/v0.1.0-preview.9.md)
[![Stack](https://img.shields.io/badge/.NET%2010-WPF%20%7C%20SQLite%20%7C%20LibRaw-512BD4?style=flat-square)](src/Vestige/Vestige.csproj)
[![License](https://img.shields.io/badge/license-MIT-2EA44F?style=flat-square)](LICENSE)

[产品定位](#产品定位与理想流程) · [界面预览](#界面预览) · [核心功能](#核心功能与规格) · [快速开始](#快速开始) · [隐私与数据](#隐私离线原则与本机数据) · [FAQ](#常见问题) · [路线图](#路线图与验证边界) · [开发与贡献](#从源码构建与开发)

</div>

---

文档更新：2026-12-28。当前预览版：[v0.1.0-preview.9](docs/releases/v0.1.0-preview.9.md)；实拍 RAW 与干净 Windows 验收尚未完成。

**[Vestige v0.1.0-preview.9](docs/releases/v0.1.0-preview.9.md)** 将整卡导入、审片回收、后期交接、RAW/JPEG 调色、照片装裱与签名工坊整合到同一个 Windows x64 便携包中；调色、RAW 显影、装裱和签名工作区仍属于实验能力。内置离线 **[使用手册](docs/使用手册.md)**，随时按 `F1` 查阅。

> [!NOTE]
> **Preview.9 新增重点**：支持按 JPEG EXIF 拍摄时间排序、单张/批量调色保存后「直接去装裱」、切图后按照片隔离保存状态与成片版本、审片范围与配对提示改进、备份冲突统计修正，以及[批量任务取消、续做与索引警告](docs/验收/长任务进度与续做.md)改进。完整进度见 [TODO.md](TODO.md)。

> [!IMPORTANT]
> **原片只读与画质保护**：编辑只保存非破坏性调整记录，绝不改写原片。导出成片时从原文件全尺寸渲染另存新文件，默认 PNG 无损编码（RAW 输出每通道 16 位 sRGB PNG）。裁切、调色和色彩转换会按设置改变画面，请始终保留原片、配方与独立备份。

---

## 产品定位与理想流程

> **Vestige —— 从相机到成片，拍完就能分享。**

我们不是要再做一个 Lightroom，也不是要做一个 Photoshop，更不是单纯的图片管理软件。Vestige 要解决的是：摄影爱好者每次拍摄了一整天、回到家之后，如何用**最少的时间、最少的操作**，快速把一组令人满意的照片分享出去。

用户不需要先学习复杂的摄影后期知识，也不需要在多个软件之间来回切换；同时，对于有专业需求的摄影师，Vestige 依然保留手动调整、精细控制和交接 Lightroom / Photoshop 的能力 —— **简单的事情足够简单，复杂的事情也有选择。**

```text
       📷 拍摄结束
            ↓
       导入相机照片
            ↓
       快速筛选照片
     淘汰 · 对比 · 保留
            ↓
        一键出图
   自动调色 · AI 智能修图*
            ↓
        一键装裱
   套用模板 · 自动填写参数
            ↓
        快速保存
    日常分享* · 无损留存
            ↓
       分享给朋友
```

> *注：上图为 Vestige 的理想工作流方向。当前预览版已打通导入、筛选对比、安全回收、自动/手动调色、装裱直达与无损 PNG / JPEG 导出；标 `*` 的「AI 智能修图（自然人像）」与「按用途保存（日常分享 / 无损留存）」仍在规划与方案验证中，详见 [TODO.md](TODO.md)。*

### 与常见工具的定位差异

| 维度 | Vestige | Lightroom Classic / Capture One | 系统看图 / 简单图片管理器 | 手机边框水印 App |
| --- | --- | --- | --- | --- |
| **核心定位** | 拍完回来一站式快筛、轻调与装裱出片 | 重度专业 RAW 后期与大型图库管理 | 单纯浏览与基础文件操作 | 导出后再传手机加边框 |
| **上手与目录成本** | 打开本地文件夹即审，无 Catalog 绑架 | 需建目录库、导入建预览，学习曲线陡 | 打开快，但缺少选片与出片闭环 | 需跨设备传图，容易压缩画质 |
| **JPG + RAW 安全清理** | 独立标记 + 完整路径 & SHA-256 核对 + 原生回收站 | 支持，但绑定目录库流程 | 通常无法安全联动清理同名 RAW | 不支持 |
| **轻调 + 装裱签名直出** | 内置自动/手动调色 + 12 版式装裱 + 本机签名工坊 | 缺少精品社交装裱与本地签名工坊 | 无 | 仅装裱，无原生 16 位链路 |
| **与专业软件协作** | 一键复制保留 RAW 给 Lightroom / 打开 Photoshop | 自身即重度编辑器 | 弱 | 无法衔接 |

---

## 为什么选择 Vestige

- **简单的事情足够简单，复杂的事情也有选择**：既支持开箱即用的快筛、一键自动调色、一键套用装裱模板出片，也保留点曲线、局部蒙版、RAW 显影与 Lightroom / Photoshop 交接。
- **无目录库绑架，打开即审**：基于本地文件夹直接浏览（.NET 10 + WPF + SQLite），递归扫描子目录，自动跳过目录链接，审片状态与浏览位置按目录持久化。
- **把文件安全放在首位**：淘汰标记仅记录决定；回收必须经完整绝对路径核对与 SHA-256 校验，**只移入 Windows 原生回收站，绝不回退为永久删除，也不清空回收站**。
- **分享隐私默认脱敏**：调色与装裱导出仅保留白名单拍摄参数（机身、镜头、焦距、光圈、快门、ISO、拍摄日期），自动剥离 GPS、序列号、MakerNote、缩略图与旧方向标记。
- **单包便携、零运行库依赖**：Release 便携 ZIP 内置自包含 .NET 运行时及官方签名的 Microsoft Visual C++ x64 CRT，解压即可运行。

---

## 界面预览

![Vestige 选片、对比、调色与装裱](site/demo.gif)

15 秒 Preview.9 运行截图演示，非实时录屏。[样片与制作说明](docs/设计草图/素材说明.md)。

| 审片 | 并排对比 |
| :---: | :---: |
| ![审片](site/assets/review.webp) | ![并排对比](site/assets/compare.webp) |
| **调色** | **装裱** |
| ![调色](site/assets/edit.webp) | ![装裱](site/assets/frame.webp) |

> *说明：以上预览图用于展示界面布局与装裱效果，不构成真实相机兼容或画质验证材料。更多对照图：[相机铭牌细节](docs/设计草图/相机铭牌细节.jpg) · [毛玻璃 / 自适应 / 美术馆对照](docs/设计草图/装裱第三轮对照.jpg) · [落款 / 悬浮 / 宽银幕 / 纸纹](docs/设计草图/装裱扩展版式.jpg) · [评审与验证](docs/装裱设计与参考作品.md#第三轮打样与验收)。*

---

## 核心功能与规格

### 工作流能力一览

| 流程阶段 | 核心能力 | 当前成熟度与边界 |
| --- | --- | --- |
| **1. 读卡器整卡导入** | 按原目录结构复制 JPG、RAW、视频与隐藏文件；估算容量；中断重试并按内容核对；绝不覆盖同名不同内容文件 | 已可用；物理拔卡与实体读卡器实测待补 |
| **2. 审片、排序与对比** | 支持 JPG/JPEG、PNG、BMP、GIF（首帧）、TIFF（首页）；网格行列可调、滚轮逐行浏览、单图/双图同步或独立缩放至 100%、按路径或 JPEG EXIF 拍摄时间排序、P/X/U 标记、筛选、撤销与恢复 | 主流程已稳定；多屏缩放与长期性能待补测 |
| **3. 可选 RAW 审查** | 按文件夹持久化开关（默认关闭）；开启后通过 LibRaw 独立解码显示（含 RAW-only），与 JPG 各自独立标记 | 传感器上限 7200 万像素；不承诺全品牌机型兼容 |
| **4. 确认后安全回收** | 复查全目录淘汰项，显示完整路径与组数；SHA-256 与文件身份二次核对；JPG 组先 RAW 后 JPG，RAW-only/非 JPEG 独立确认 | 仅支持本地固定磁盘原生回收站（recycle-only） |
| **5. 后期交接** | 一键复制保留项唯一匹配的 RAW 供 Lightroom 导入；明确选择当前 JPG 或配对 RAW 用 Photoshop 打开 | 已验证交接与校验路径；外部实机启动待补测 |
| **6. 调色与局部编辑** | 支持 JPEG 与显式打开的 RAW；自动调色（`Ctrl+U`）、自动白平衡、交互直方图、RGB/单通道点曲线、HSL、三向分级、构图裁切、画笔/渐变蒙版、历史快照、`.vestige-edit` 配方、批量同步与后台导出 | 实验预览；保存后支持「直接去装裱」 |
| **7. 装裱与签名工坊** | 6 套成品示例、12 种版式统一六位置排版、EXIF 自动读取/手填、8 种固定画幅补边、5 家品牌标识按需管理、本机生成草签/连笔/手写/印章（透明 PNG/SVG）、单张与批量导出 | 实验预览；支持 16 位 PNG 主体保真装裱 |
| **8. 成片库、任务恢复与备份** | 成片库追踪来源原片与输出副本；批量任务逐项持久化并支持重启续做；完整 `.vbackup` 导出与合并/覆盖恢复（恢复前自动安全备份） | 已可用；跨设备迁移与真实断电恢复待现场验收 |

### 支持格式与技术规格

| 项目 | 规格说明 |
| --- | --- |
| **运行平台** | Windows 10 / 11 x64（暂不规划 macOS / Linux） |
| **审片输入格式** | `JPG` / `JPEG`、`PNG`、`BMP`、`GIF`（首帧）、`TIFF`（首页） |
| **可选 RAW 识别扩展名** | `ARW`、`CR2`、`CR3`、`NEF`、`NRW`、`RAF`、`ORF`、`ORI`、`RW2`、`PEF`、`DNG` 等（见[注册表](src/Vestige/Library/RawFormats.cs)）；解码能力取决于 LibRaw 及具体机型/压缩模式；`.TIF/.TIFF` 暂不自动作为 RAW 伴侣 |
| **尺寸与画布上限** | RAW 传感器与装裱输入上限 **7200 万像素**；装裱输出画布上限 **1.5 亿像素**（单边 ≤ 65535 px）；透明签名 PNG ≤ 16 MB 且 ≤ 1600 万像素 |
| **导出格式与位深** | 默认无损 **PNG**（RAW 调色为每通道 16 位 sRGB，装裱保留照片主体 16 位像素；普通 JPEG/8 位图为 8 位 PNG）；可选 **8 位 JPEG（质量 95，有损）** |
| **元数据白名单** | 保留：机身、镜头、焦距、光圈、快门、ISO、拍摄日期；**自动剥离**：GPS、机身/镜头序列号、MakerNote、内嵌缩略图、旧 Orientation 标记 |

<details>
<summary><b>展开查看详细功能规则与边界（RAW 审查、recycle-only 回收、调色与 12 套版式规范）</b></summary>

### 打开照片与可选 RAW 审查
- **打开入口**：`Ctrl+O` 打开文件夹，`Ctrl+Shift+O` 打开单张图片并定位其所在目录；扫描中可按 `Esc` 取消。支持默认相对路径排序，或按 JPEG 拍摄时间（最早 / 最新优先）排序，详见[使用手册](docs/使用手册.md#审片与比较)。
- **RAW 审查开关**：首次打开目录默认关闭且按目录记住。关闭时不解码注册表 RAW 也不提取内嵌预览；开启后识别的 RAW（含 RAW-only）各自成为独立审片项，JPG 与 RAW 分别保存决定。标记 JPG 不会触发关联 RAW 解码。
- **网格操作范围**：无勾选时 P / X / U 作用于当前焦点并在单图审片时前进至下一张待审照片；勾选后作用于全部勾选项（含不在本页项），对比视图仅作用于当前操作侧。

### 确认后安全回收规则
- 点击「复查淘汰项」会检查整个目录的淘汰项（不限当前勾选），并重新扫描同目录同主名、大小写不敏感的唯一配对 RAW，不跨目录或按近似名称猜测。
- 以下情形整组跳过：存在多个 JPG/RAW 候选、文件变化或路径不安全、关联 RAW 已标记保留。准备清单时计算 SHA-256（不解码图片），执行前二次核对身份与决定，清单只缩不扩。
- 每组**先回收 RAW，再回收 JPG**；RAW 失败则保留 JPG（操作非事务，失败时按结果逐项复查）。RAW-only 和 PNG 等其他受支持图片支持独立确认回收。
- 仅支持**本地固定磁盘**普通文件（网络盘、可移动介质与目录链接不支持）。回收站不可用或未确认成功时报错并保留源文件，绝不回退永久删除；该 recycle-only 路径已通过包含约 1 TB 文件保留场景的测试。`Ctrl+Z` 只撤销审片决定，恢复文件请使用 Windows 回收站。

### 调色与局部编辑（预览）
- 选中 JPEG 点「调色」仅处理该 JPEG；点「处理 → 调色 RAW 原片」可不开启全目录 RAW 审查直接显影唯一配对 RAW，或通过「文件 → 选择 RAW 调色…」手动指定。
- `Ctrl+U` 自动调整曝光、对比度、高光、阴影、黑白场、自然饱和度与饱和度（重复执行不叠加，`Ctrl+Z` 一步撤销）；`Ctrl+Shift+U` 单独自动白平衡。
- 调整、历史和快照自动保存在本机，可另存 `.vestige-edit` 配方迁移。`Ctrl+S` 后台全尺寸导出，默认归档至 Windows「图片」下 `Vestige` 目录并登记成片库；保存成功后可直接点击「直接去装裱」。详见[调色工作区与限制](docs/调色与局部编辑实验.md)。

### 装裱、品牌标识与签名工坊（预览）
- **版式与排版**：右侧 6 张实时示例卡（经典画廊、相机铭牌、美术馆典藏、电影宽银幕、120 胶片边孔、极简悬浮）；12 种版式（画廊、相机铭牌、摄影画册、毛玻璃、取色卡、胶片、自适应、美术馆、落款、悬浮、宽银幕、纸纹）统一支持上/下两行共 6 个排版位置，支持基础边宽 0%–25%、底部留白 0%–35%、等宽锁定、内框压痕、圆角 0%–12%、8 种固定画幅只补边不裁切。详见[装裱设计与参考作品](docs/装裱设计与参考作品.md#f2-十二套版式规范)。
- **元信息与示例值提醒**：缺失拍摄信息时预览会提示示例字段（导出前请核对），手填字段整批共用、未修改字段逐张读取，可一键「恢复自动读取」或关闭相机元信息。
- **品牌标识与签名工坊**：不随包内置厂商商标；支持导入授权 PNG 或在确认使用权后从 Sony、Canon、Nikon、FUJIFILM、Leica 官网按需下载（详见[品牌标识](docs/品牌标识.md)）。签名工坊支持本机生成草签、连笔、手写与印章，`Ctrl+G` 对比 14 组草签，`Ctrl+P` 照片试签，可另存透明 PNG / SVG 及收藏版号（详见[摄影签名](docs/摄影签名.md)）。
- **导出保护**：导出前校验已预览照片 SHA-256，单张自动编号、批量跳过同名冲突，绝不覆盖已有文件。

</details>

---

## 快速开始

### 下载便携版（推荐）

当前预览版 `v0.1.0-preview.9` 可从 [GitHub Releases](https://github.com/moye12325/Vestige/releases/tag/v0.1.0-preview.9) 下载，包含 `Vestige-v0.1.0-preview.9-win-x64.zip` 与同名 `.sha256` 校验文件；发布范围、已知问题与限制详见[发行说明](docs/releases/v0.1.0-preview.9.md)。

1. 从 Release 页面下载 `Vestige-v0.1.0-preview.9-win-x64.zip` 与 `Vestige-v0.1.0-preview.9-win-x64.zip.sha256`（请勿下载 Source code）。
2. （推荐）在 PowerShell 中核验文件完整性：
   ```powershell
   Get-FileHash .\Vestige-v0.1.0-preview.9-win-x64.zip -Algorithm SHA256
   Get-Content  .\Vestige-v0.1.0-preview.9-win-x64.zip.sha256
   ```
3. 将 ZIP **完整解压**到一个独立目录，双击运行 `Vestige.exe`（按 `F1` 可离线查看内置使用手册）。

> **便携包运行环境**：Windows 10/11 x64。便携包已随附自包含 .NET 运行时与 RAW 解码所需的官方 Microsoft Visual C++ x64 CRT（构建时核对 Microsoft 签名与 x64 架构，清单记录于包内 `vc-runtime-manifest.json`），无需另行安装 .NET SDK 或运行库。**请勿单独复制 `Vestige.exe`，也不要从系统目录手动拼凑 DLL。**

### 快捷键速查

| 场景 | 快捷键 | 说明 |
| --- | --- | --- |
| **全局** | `Ctrl+O` / `Ctrl+Shift+O` | 打开文件夹 / 打开单张图片并定位目录 |
| | `F1` | 打开离线使用手册 |
| **审片网格** | `方向键` / `Page Up` / `Page Down` | 移动焦点 / 翻页（滚轮一格移动一行） |
| | `Space` / `单击` | 勾选或取消勾选照片 |
| | `P` / `X` / `U` | 保留 / 标记淘汰（不删文件）/ 恢复待定 |
| | `Enter` / `双击` | 进入大图查看 |
| | `C` | 勾选恰好两张时进入并排对比 |
| | `Ctrl+Z` / `Esc` | 撤销最近一次标记 / 取消扫描 |
| **大图与对比** | `Ctrl+滚轮` / `双击` / `1` / `F` | 围绕指针缩放 / 切换 100% 与适屏 / 1:1 / 适应窗口 |
| | `[` / `]` / `S` / `F11` / `Esc` | 对比切换操作侧 / 同步缩放平移 / 全屏 / 返回网格 |
| **调色工作区** | `Ctrl+U` / `Ctrl+Shift+U` | 自动调色 / 自动白平衡 |
| | `Ctrl+S` / `Ctrl+Z` / `Ctrl+Y` | 后台保存副本 / 撤销 / 重做 |
| | `Ctrl+Shift+C` / `Ctrl+Shift+V` | 复制 / 粘贴全局调整 |
| | `\` / `Y` / `Z` / `J` | 查看原图 / 前后对照 / 100% 细节 / 溢出警示 |
| **装裱与签名** | `Ctrl+S` | 装裱窗口后台保存副本 |
| | `Ctrl+G` / `Ctrl+P` | 签名工坊比较十四组草签 / 用当前照片试签 |

---

## 隐私、离线原则与本机数据

- **默认完全离线、零遥测、零账号**：Vestige 不采集使用数据、不上传照片、不强制登录任何账号，导入、审片、回收、调色、装裱和签名均可全程离线完成。
- **唯一的主动联网场景**：仅在「管理品牌标识…」中由用户勾选授权确认并点击「从官网下载并校验」或「查看官网使用条款」时发起单次请求，只获取选定的厂商标识文件，绝不发送任何照片或 EXIF 信息。
- **本机数据存储位置**：所有审片决定、浏览位置、RAW 模式、调色历史、装裱预设、成片索引与外部程序设置均保存在 `%LOCALAPPDATA%\Vestige`（可在「文件 → 打开数据目录」直达，并通过「文件 → 导出完整备份… / 恢复完整备份…」生成或恢复 `.vbackup` 迁移包，详见[备份与迁移手册](docs/wiki/备份与迁移.md)）。
- **如何升级与彻底卸载**：升级前建议先导出 `.vbackup` 备份，将新版本 ZIP 解压至新目录即可自动沿用本机数据；如需彻底卸载，删除解压后的程序目录以及 `%LOCALAPPDATA%\Vestige` 即可（不会触碰你的原片与已导出的成片目录）。

---

## 常见问题

<details>
<summary><b>1. 按 X「标记淘汰」会立刻删除照片吗？误删怎么恢复？</b></summary>

不会。按 `X` 仅在本地 SQLite 中记录“淘汰”标记，不触碰任何磁盘文件。只有点击「复查淘汰项」、核对完整绝对路径并点击确认后，才会将文件移入 **Windows 系统回收站**（绝不永久删除）。如需恢复已回收文件，请直接到 Windows 回收站还原；`Ctrl+Z` 仅撤销审片决定。
</details>

<details>
<summary><b>2. 为什么打开文件夹后看不到 RAW 照片？</b></summary>

为了保证默认打开速度，「审查 RAW」对首次打开的目录默认关闭。若希望在网格中浏览并独立标记 RAW（含纯 RAW 照片），勾选顶栏的「审查 RAW」即可（设置按目录记忆）。若只想对某张已选中的 JPEG 显影其同名 RAW，无需开启全目录开关，直接点「处理 → 调色 RAW 原片」即可。
</details>

<details>
<summary><b>3. 调色后为什么磁盘上还没生成新图片？成片默认存在哪？</b></summary>

编辑过程中的自动保存只保存非破坏性调整记录、历史和快照，不会改写原片。需要生成独立图片时请按 `Ctrl+S`（或点「保存副本」）。成片默认归档在 Windows「图片」目录下的 `Vestige` 文件夹中，按来源目录和类型分组，并可在主窗口「成片库」随时搜索与定位。
</details>

<details>
<summary><b>4. 为什么装裱里不直接内置 Sony / Canon / Nikon / Leica 商标图形？</b></summary>

出于商标合规考虑，Vestige 不随安装包分发任何相机厂商商标。缺失标识时会自动回退为清晰文字；用户可在「管理品牌标识…」中导入自有授权 PNG，或在确认有权使用后按需从厂商官网下载并校验。
</details>

<details>
<summary><b>5. 是否计划支持 macOS 或 Linux？</b></summary>

当前阶段聚焦做好 **Windows x64** 原生桌面体验（WPF + Windows 原生回收站与资源管理器集成），macOS 与 Linux 不在当前路线范围内。
</details>

---

## 路线图与验证边界

### 阶段演进

- **已交付基线（Preview.1 – Preview.9）**：整卡导入与重试、本地选片与双图对比、JPEG EXIF 拍摄时间排序、可选 RAW 审查（LibRaw）、安全 recycle-only 联动与独立回收、Lightroom / Photoshop 交接、RAW/JPEG 调色与局部蒙版、12 版式装裱与本地签名工坊、调色直达装裱、批量任务中断续做、成片库追踪与 `.vbackup` 完整备份迁移。
- **RC 正式候选门槛（进行中）**：多品牌实拍 RAW 兼容与性能矩阵（[#29](https://github.com/moye12325/Vestige/issues/29)）、干净 Windows / 物理读卡器与异常恢复现场验收（[#30](https://github.com/moye12325/Vestige/issues/30)）、自动调色实拍样本评估与保护亮部优化（[#32](https://github.com/moye12325/Vestige/issues/32)）。
- **面向「拍完就能分享」的下一阶段候选**：RAW 审片内嵌预览加速、按用途保存（日常分享 / 无损留存）、AI 自然人像快速修图、高 DPI 与界面缩放偏好、WebP / HEIC 评估。详见 [TODO.md](TODO.md) 与 [实施路线图](docs/superpowers/plans/2026-12-22-preview8-to-v02-roadmap.md)。

### 当前验证状态（非 RC）

| 类别 | 已验证基线 | 尚未完成 / 明确限制 |
| --- | --- | --- |
| **自动化回归** | 1,090+ 项 Release 测试覆盖扫描、模式持久化、独立决定、撤销、排序、解码边界、配对与回收准备/失败处理、批量任务恢复、备份合并与回滚；使用**程序生成的有效 CFA DNG** 验证原生 LibRaw 适屏与全尺寸解码（改名位图仅用于拒绝边界测试） | 自动化和合成素材不能替代真实相机目录、多机型压缩变体与长时间使用验证 |
| **实拍抽样** | 已在隔离副本完成[审片与交接](docs/实拍审片验收.md)、[装裱导出](docs/实拍装裱验收.md)和[性能抽样](docs/实拍性能验收.md)；recycle-only 路径通过约 1 TB 保留场景测试 | 多品牌真实 RAW 色彩/方向/峰值内存（#29）、自动调色实拍盲评（#32）、长时选片内存曲线 |
| **环境与外设** | 开发机与 GitHub Actions Windows runner 全量打包、解压及隐藏启动检查通过 | 无开发环境干净 Windows 人工验收（#30）、实体读卡器拔插、Lightroom / Photoshop 实物启动、广色域与校色屏复核 |
| **已知交互提示** | 键盘与鼠标主路径已验证 | 使用辅助功能切换 RAW 交接选项时列表或计划可能未同步（#71、#67），当前请使用空格键切换并核对清单 |

---

## 从源码构建与开发

### 环境要求
- **操作系统**：Windows 10 / 11 x64
- **SDK**：[.NET 10 SDK](https://dotnet.microsoft.com/)
- **原生依赖**：从源码开发与调试 RAW 解码功能需本机具备兼容的 Visual C++ x64 运行库
- **文档校验（可选）**：Python 3（用于运行 `tools/check-release-docs.py`）

### 常用命令

```powershell
# 启动应用（可附带目录或单张照片路径）
dotnet run --project src/Vestige
dotnet run --project src/Vestige -- "D:\Photos"

# Release 编译与全量自动化测试（测试使用隔离临时目录，不污染正式数据）
dotnet build src/Vestige/Vestige.csproj --configuration Release
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release

# 检查版本说明、下载链接与文档日期一致性
python -X utf8 tools/check-release-docs.py
```

### 仓库结构

```text
Vestige/
├── src/Vestige/                 # WPF 主程序（.NET 10 Windows x64）
│   ├── Imaging/                 # LibRaw / WIC 解码、调色渲染管线、局部蒙版、装裱排版与导出
│   ├── Library/                 # 目录扫描、RAW 注册表、SQLite 存储、备份迁移、读卡导入、安全回收
│   └── Assets/                  # 应用图标与静态资源
├── tests/Vestige.Tests/         # MSTest 自动化测试套件（含合成 CFA DNG 运行时测试与隔离存储）
├── tools/                       # 打包验收脚本、CRT 收集、文档校验与实拍评测工具（Frame/Review/SpeedProof）
├── docs/                        # 使用手册、产品需求、发行说明、验收记录与设计草图
├── third-party-licenses/        # 第三方依赖许可原文（随 publish 自动分发）
├── LICENSE                      # Vestige 自身代码许可（MIT）
├── THIRD-PARTY-NOTICES.md       # 第三方组件出处、许可与固定源码清单
├── TODO.md                      # 当前进度、待办与跨会话交接记录
└── AGENTS.md                    # 跨会话开发与验收协作规范
```

### CI 打包与发布门槛
- `.github/workflows/windows.yml` 在每次 PR、`main` 提交、手动构建和标签发布前运行全量测试、Release 打包、生成便携 ZIP 与 `.sha256` 并执行解压验收：涵盖 RAW 缩略图／预览／全尺寸解码、SQLite 读写、合成整卡复制与重试、配对 DNG 自动调色与 16 位 PNG 装裱逐像素回读、签名 PNG、装裱 JPEG 回读、临时文件清理、包内依赖加载路径、缺失 CRT 拒绝及应用隐藏启动。任意步骤失败均阻断上传与发布。
- 发布标签以 [docs/releases/current.txt](docs/releases/current.txt) 为准；发版前同步更新相关文档并由 CI 自动运行 `python -X utf8 tools/check-release-docs.py` 校验。开发版与 CI 构建不会冒用发行版号，按 `F1` 可查看本机版本标识。

### 参与贡献与问题反馈

欢迎通过 [GitHub Issues](https://github.com/moye12325/Vestige/issues) 和 Pull Request 参与改进：

1. **反馈问题 / 提出建议**：请写明 Windows 版本、Vestige 版本（按 `F1` 可见）、复现步骤、实际结果与期望结果；**切勿上传包含个人隐私或未授权的原片**。
2. **提交代码或文档变更**：
   - 先阅读 [AGENTS.md](AGENTS.md) 和 [TODO.md](TODO.md) 了解任务状态与协作约束；
   - 代码改动需附带隔离环境的回归测试，并在提交前通过 `dotnet test tests/Vestige.Tests/Vestige.Tests.csproj -c Release`；
   - 文档改动需核对相对链接并运行 `python -X utf8 tools/check-release-docs.py` 与 `git diff --check`。

---

## 文档导航

| 主题 | 文档 | 说明 |
| --- | --- | --- |
| **快速上手** | [使用手册](docs/使用手册.md) | 导入、审片、调色、装裱、快捷键与常见问题（应用内 `F1`） |
| 当前预览版 | [v0.1.0-preview.9](docs/releases/v0.1.0-preview.9.md) | 本版变更、下载校验与已知限制 |
| **项目进度** | [TODO 与交接记录](TODO.md) · [协作规则](AGENTS.md) | 当前进度、待办优先级、发版条件与交接规范 |
| **产品与对齐** | [第一版产品需求](docs/第一版产品需求.md) · [需求对齐分析](docs/需求对齐分析.md) | 目标范围、交付核对与当前偏差 |
| **专项设计** | [调色与局部编辑](docs/调色与局部编辑实验.md) · [装裱设计与参考](docs/装裱设计与参考作品.md) | 调色能力边界、12 版式规范与打样评审 |
| **署名与标识** | [摄影签名](docs/摄影签名.md) · [品牌标识](docs/品牌标识.md) | 本机签名生成、厂商标识获取与使用权边界 |
| **数据与性能** | [备份与迁移手册](docs/wiki/备份与迁移.md) · [性能验收方案](docs/性能验收方案.md) | `.vbackup` 迁移指南、性能评测项与记录方法 |
| **合规声明** | [LICENSE](LICENSE) · [第三方声明](THIRD-PARTY-NOTICES.md) | 自身 MIT 许可、依赖出处、许可原文与固定源码清单 |

> *早期架构与设计参考：[审片工作区设计](docs/审片工作区设计.md) · [第一版交互规格](docs/第一版交互规格.md) · [技术架构与选型](docs/技术架构与选型.md) · [第一版开发计划](docs/第一版开发计划.md)（最新行为与范围以本页、产品需求及发行说明为准）。*

---

## 致谢与开源许可

Vestige 的实现离不开以下优秀开源技术与组件：[.NET / WPF](https://github.com/dotnet/wpf)、[LibRaw](https://www.libraw.org/) 与 [LibRawWrapper](https://github.com/HurlbertVisionLab/LibRawWrapper)、[SQLite / Microsoft.Data.Sqlite](https://www.sqlite.org/) 以及 Adobe DNG SDK 1.4。

- **Vestige 自身代码**：采用 [MIT License](LICENSE)，随 Windows 便携包在根目录提供 `LICENSE`。
- **RAW 解码依赖**：使用 `HurlbertVisionLab.LibRawWrapper 1.0.2.3`（包装层 MIT），其内含的 `LibRaw 202502` 快照采用 LGPL 2.1 / CDDL 1.0 双许可，本项目选择 **CDDL 1.0** 分发路径；CI 自动下载、校验两份固定版本源码并随包放入 `third-party-sources/`。
- **其他第三方组件**：Adobe DNG SDK 1.4 原始 MIT 通知、.NET Runtime、`Microsoft.Data.Sqlite` 与 `SQLitePCLRaw` 的许可原文均保存在 `third-party-licenses/` 并由发布规则自动复制到包内，完整来源与核验证据见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
