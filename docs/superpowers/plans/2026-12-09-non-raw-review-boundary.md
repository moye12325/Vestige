# 非 RAW 审片边界与 RAW 文件关联实施计划

> **状态：历史计划，已被 [多品牌 RAW 绑定范围修正](2026-12-09-multibrand-raw-binding.md) supersede。** 当时“永久不审查 RAW、仅 ARW”的边界已被用户后续澄清修正；保留本文件用于记录之前的测试和验证结果。

> **For agentic workers:** Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox syntax for tracking.

**Goal:** 按用户 2026-12-09 明确的需求，限定审片为非 RAW 图片，RAW 关联只为后续显式文件操作服务，并纠正偏离的文档。

**Architecture:** 保留 PhotoFile、PhotoIdentity 和 ReviewStore 的单图状态。FolderCatalog 继续只输出受支持的非 RAW 图片；ImageThumbnails 在打开文件前再次校验扩展名。新增独立、按需调用的 RawFileAssociations，仅枚举同目录文件名和属性，不读取文件内容，不由网格、标记或预览调用。

**Tech Stack:** C# / .NET 10 / WPF / SQLite / MSTest，沿用现有独立工作区与依赖。

## Global Constraints

- 需求来源为本轮用户明确提供的产品边界；不再要求确认同一边界。
- RAW-only 不显示，不提取内嵌预览；RAW 解码只属于未来编辑操作。
- 审片决定属于非 RAW 图片；本次不修改数据库结构、不做整组标记迁移。
- 明确关联先限定同目录、同主名的 JPG/JPEG 与 ARW，大小写不敏感；多 JPG/JPEG 或多 ARW 候选均视为歧义，不返回可直接操作的 RAW。
- 非 JPG/JPEG 不自动关联 ARW；跨目录、近似文件名、目录链接不匹配。文件操作前仍须重新核对并由用户确认。
- 不实现整卡导入、回收或后期 UI；本次关联模块是这些计划功能的基础，未接入现有审片路径。
- 不访问个人照片或个人数据库；合成图像只验证代码和解码边界，不代表真实相机或性能验收。

## Task 1: 审片与解码边界

Files: tests/Vestige.Tests/ReviewBoundaryTests.cs, src/Vestige/Imaging/ImageThumbnails.cs。

- [x] 编写混合目录、RAW-only、锁定 RAW 时保存/撤销审片决定的测试。
- [x] 用有效 BMP 内容伪装为 RAW 扩展名，先确认缩略图和两种预览入口当前确实会解码该文件；正常 BMP 是对照。
- [x] 在共同 Decode 入口、FileStream 打开前增加受支持扩展名校验，使 RAW 和其他不支持格式返回空结果。
- [x] 运行过滤测试，确认正常图片仍可解码、RAW 不进入解码。

## Task 2: 独立 RAW 文件关联

Files: src/Vestige/Library/RawFileAssociations.cs, tests/Vestige.Tests/RawFileAssociationsTests.cs。

Interface: RawFileAssociations.Find(PhotoFile image) -> RawFileAssociation，包含审片图、JPG/JPEG 候选路径和 ARW 候选路径；仅唯一双方匹配时 MatchedRawPath 非空；IsAmbiguous 明确歧义。

- [x] 先写同目录配对、JPEG/大小写、跨目录隔离、RAW-only、缺失配对、近似主名、多个候选、非 JPG 和原片独占锁测试，并确认缺少关联模块导致失败。
- [x] 实现只枚举文件元数据的关联查询，不调用任何图像解码或存储模块；不跳过访问错误以免误报唯一匹配。
- [x] 运行关联测试及完整回归，确认锁定 RAW 内容不妨碍扫描、关联、标记或撤销。

## Task 3: 需求、偏差与发布条件

Files: README.md, TODO.md, docs/第一版产品需求.md, docs/第一版交互规格.md, docs/第一版开发计划.md, docs/性能验收方案.md, docs/需求对齐分析.md。

- [x] 删除现行计划中的 RAW-only 预览、按快门计数和整组状态迁移，保留单图标记与现有图片身份。
- [x] 区分已实现的关联基础与尚未实现的导入、回收、复制 RAW、Photoshop 交接，补充偏差分析和可继续推进的顺序。
- [x] 完整执行 Release 测试、应用 Release 构建、git diff --check，复查全部修改及文档链接；记录结果与真实样本限制。

## 验收命令

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
dotnet build src/Vestige/Vestige.csproj --configuration Release
git diff --check
```

## 执行与验证记录（2026-12-09）

- 解码边界先运行新测试，9 项不支持扩展名用例失败、6 项通过；加入统一入口校验后，15 项边界测试通过。
- 关联测试先因缺少 RawFileAssociations 编译失败，新增独立模块后完整回归通过；补充多个 RAW 候选快照测试后，Release 完整测试为 **60 通过、0 失败、0 跳过**。
- 应用 Release 构建通过，**0 警告、0 错误**；git diff --check 通过，仓库 Markdown 本地链接检查通过。
- 独立只读代码审查覆盖两个生产代码文件、测试及相关调用链，未发现需修复的问题；确认 RAW 关联没有审片/UI 调用方，未引入组级决定或 RAW 预览。
- 已同步 README、TODO、产品需求、交互、架构、开发计划、工作区设计、性能方案，并新增需求对齐分析。静态草图保留为历史布局示意，其文字以现行规格为准。
- 限制：扩展名防护不鉴定文件真实内容；锁文件用例结合源码核对验证调用边界，不是文件访问审计。多个 RAW 候选使用构造快照测试，没有开启 Windows 大小写敏感目录进行实测。
- 未访问个人照片或个人数据库，未进行本轮完整 GUI、真实相机、DPI、性能、第三方软件或文件操作验收。本轮修改尚未提交、推送或发布，远程 CI 待核对对应后续提交。
