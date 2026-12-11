# Vestige 功能清单

更新于 2026-12-11。当前平台为 Windows x64，已发布版本为 [v0.1.0-preview.4](docs/releases/v0.1.0-preview.4.md)。勾选表示实现或注明的自动化验证已完成；不代表真实照片、干净 Windows 或整阶段验收完成。

## 当前交付与偏差

普通图片审片维持原有网格、单图／批量标记、撤销、筛选、持久化和双图 100% 对比。新增默认关闭、按文件夹持久化的 RAW 模式：开启后 RAW（含 RAW-only）为独立项，决定不与 JPG 共享。LibRaw 路径支持缩略图、预览和完整分辨率，传感器上限 7200 万像素。多品牌扩展名注册表不保证所有相机兼容。

JPG/JPEG 联动回收已接入完整路径确认；歧义、文件变化或 RAW 已保留时整组跳过，先 RAW 后 JPG。Vestige 只移入 Windows 回收站，不清空回收站或永久删除其中已有项目；无法确认成功时不退化为永久删除。recycle-only 路径已通过包含约 1 TB 文件保留场景的测试。RAW-only 与其他非 JPEG 的淘汰决定可保存，但本版回收窗口只处理 JPEG 组，其他项保留并显示诊断。

## 已实现及自动化基线

- [x] 打开本地目录／图片定位；递归扫描、跳过目录链接、相对路径排序、可设置网格行列。
- [x] 单击勾选、单张／批量标记、状态筛选、撤销和 SQLite 恢复。
- [x] 普通图片单图、双图对比、同步与独立缩放平移、100% 和键盘操作。
- [x] RAW 开关首次默认关闭、按文件夹保存；开启时 JPG 和 RAW 独立出现，RAW-only 可审查。
- [x] 关闭 RAW 时解码入口拒绝注册表 RAW；缓存不绕过开关，标记 JPG 不解码关联 RAW。
- [x] `HurlbertVisionLab.LibRawWrapper 1.0.2.3` / LibRaw 缩略图、预览、100% 路径，传感器尺寸不超过 7200 万像素；损坏文件和取消处理。
- [x] 有效生成 CFA DNG 原生运行时测试通过；不是改名 BMP。该测试验证运行路径，不代表真实相机兼容性或性能。
- [x] 同目录、同主名、大小写不敏感、双方唯一的 JPG/JPEG ↔ RAW 元数据关联；缺失／歧义诊断，不猜测。
- [x] 淘汰 JPG 组确认窗口显示完整路径、组数、实际文件数；执行前重扫与核对，RAW 已保留或文件／决定变化时整组跳过。
- [x] 每组 RAW 先于 JPG；RAW 失败保留 JPG；逐文件失败／跳过结果，回收与审片撤销分开。
- [x] 修复并验证 Windows 原生回收可能回退为永久删除的问题；回收失败时保留源文件，不做永久删除回退，也不清空系统回收站。已通过包含约 1 TB 文件保留场景的测试。
- [x] RAW-only 和其他非 JPEG 淘汰决定保留，回收准备诊断说明本版跳过。
- [x] Windows workflow 既有自动测试、Release 构建、便携 ZIP、SHA-256 与解压启动检查。
- [x] 添加 wrapper MIT、LibRaw 双许可原文、版权与内含组件声明；固定版本来源及 CDDL 源码获取指引见 [第三方声明](THIRD-PARTY-NOTICES.md)。补齐 .NET Runtime、Microsoft.Data.Sqlite 和 SQLitePCLRaw 的许可原文与第三方通知。

## preview.3 发布记录与遗留验收

- [x] `v0.1.0-preview.3` 已发布，Windows x64 ZIP 与 SHA-256 附件已上传；已从 Release 独立下载 ZIP 并核对公开 SHA-256、GitHub asset digest 和必需归档内容。
- [x] 标签 workflow 在提交 `e803bc8` 上通过完整测试、ZIP 打包、解压启动检查和 Release 发布：[GitHub Actions 运行记录](https://github.com/moye12325/Vestige/actions/runs/48526967809)。
- [x] CI 从固定清单下载并校验两份第三方源码归档；发布步骤对 ZIP 执行 SHA-256 校验。
- [x] 项目配置自动将 `THIRD-PARTY-NOTICES.md` 和整个 `third-party-licenses/` 复制到 publish。
- [x] `tools/third-party-sources.json` 固定两份源码 URL／SHA-256／大小；NuGet 包、DLL、PDB 与固定源码关系已记录，使用未修改的 NuGet DLL。
- [x] 从 Release 独立下载完整 ZIP，SHA-256 与公开校验文件和 GitHub asset digest 一致（`e5be15da7e25da44cc1a0a037fe06dfd412035c693c28c906c36dceb12f662bd`）；检查 428 个条目以及应用、原生依赖、许可树和固定源码归档清单。
- [ ] Windows 回收确认界面、取消、锁定文件、部分失败、固定磁盘回收和从回收站恢复的人工验收。
- [ ] 干净 Windows 安装／启动和不同显示缩放下的 100% 验证。

当前本地没有真实相机 JPG/RAW 样本。预览版说明须明确该限制，不宣称相机兼容清单已验收或真实性能达标。原生 API 自动化和合成文件不替代真实目录、相机素材和长时间性能验证；recycle-only 回收路径已通过包含约 1 TB 文件保留场景的测试。

## 真实照片到位后

- [ ] 多品牌、机型、压缩变体的真实 RAW 解码，方向、色彩、100% 和失败隔离；记录素材来源与授权。
- [ ] 同一拍摄目录中 JPG/RAW 独立审片、决定冲突与回收完整路径核对；仅使用素材副本。
- [ ] 首屏、翻页、预览、100%、长时间选片与峰值内存记录；注明硬件、显示缩放、缓存、版本及样本。
- [ ] 检查 `.TIF/.TIFF` 相机 RAW 与普通 TIFF 混用的边界，未来只能按可靠机型配置或人工指定支持，不自动猜测绑定。

## 后续功能

- [ ] 读卡器整卡导入：JPG/RAW 完整复制、相对目录结构、进度、冲突、中断恢复与失败重试；完成后可拔卡。
- [ ] 保留项关联 RAW 复制到指定目录，处理缺失、歧义与冲突，再供 Lightroom 导入；当前未实现。
- [ ] 明确选择当前 JPG 或关联 RAW 交给 Photoshop，配置外部程序并报告启动失败；当前未实现。
- [ ] 规划 RAW-only 和其他非 JPEG 的显式回收确认流程；本版只保存决定及诊断。
- [ ] EXIF 拍摄时间排序、WebP/HEIC、MTP/PTP 相机直连按后续需求评估。
- [ ] 编辑单独规划：RAW 调色、颜色处理、白平衡、裁切、可编辑版本、局部画笔、蒙版、图层及 PSD 互操作。
- [ ] 确定 Vestige 自身代码许可证；第三方许可不替代项目授权。

## 正式版条件

完整导入、审片和后期交接走通；真实多品牌样本与干净 Windows 验收；明确实际解码支持范围及已知限制；依赖、项目与素材许可收尾；提供可复测性能记录。macOS 不属于当前路线。详见[需求对齐分析](docs/需求对齐分析.md)和[第一版产品需求](docs/第一版产品需求.md)。

## RAW 运行环境与分发补充

- [x] preview.4 从 Visual Studio 官方 REDIST 目录收集 Microsoft 签名的 x64 CRT；随 self-contained .NET 便携包提供，无需用户另装运行库，不复制 System32 DLL。包内清单记录 CRT 来源、版本、签名和 SHA-256。
- [x] 每次 PR/main、手动和标签构建均打包验收，检查包内 .NET／CRT／LibRaw／SQLite 加载路径、RAW 缩略图／预览／全尺寸、SQLite 读写、缺 CRT 拒绝和隐藏启动；失败不上传包或发布。
- [x] preview.4 标签构建发布成功：191 项测试全部通过；从 Release 独立下载 68,600,841 字节 ZIP，与公开校验文件和 GitHub digest 核对一致；Windows 10 22H2 下含空格和中文的新目录解压，RAW 三种解码、SQLite 读写、包内依赖、缺 CRT 负例和隐藏启动复测通过。详见 [preview.4 验收记录](docs/releases/v0.1.0-preview.4-verification.md)。
- [ ] 在干净 Windows 上验证无需预装 .NET／VC++ 运行库即可启动和 RAW 解码。
- [x] 从 Adobe 官方 DNG SDK 1.4 取得完整 MIT 通知及原始 `permissions.dox`；记录包来源、固定源码、构建配置和核验摘要。
