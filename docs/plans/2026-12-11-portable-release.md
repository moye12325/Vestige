# Windows 便携版发布计划

用户已授权实现、测试、推送和发布，要求 GitHub 构建包解压可用。发布 v0.1.0-preview.4，保留 preview.3 标签和附件。

## 设计

.NET 继续 self-contained。Visual C++ CRT 仅从 GitHub Windows runner 中 Visual Studio 官方 REDIST 的 x64 CRT 目录获取，随应用目录分发，不复制 System32。记录每个文件的版本、签名与 SHA-256；缺少官方来源、有效 Microsoft 签名或必要组件立即失败。声明分发来源和使用条款。

增加仅供发行验证的 --verify-package 命令：生成的 CFA DNG 解码、SQLite 内存数据库读写、核对实际加载的 CRT、LibRaw、SQLite 与 CoreCLR 均在应用目录，生成 JSON 报告。与 --verify-raw 和正常启动共存，不改变审片和回收行为。

## 执行与验收

1. 修正已发布 preview.3 的过时发行说明，读回核对，不更换标签/附件。
2. 先添加压缩包验收脚本，确认旧包因缺少 CRT 失败；脚本验证清单/哈希、发行验证命令、缺失依赖负例与隐藏启动。
3. 实现官方 CRT 收集脚本、发行验证命令，接入标签与手动 GitHub workflow；报告作为 CI artifact 保存。所有 PR/main 也执行打包验收，避免只在发标签时发现错误。
4. 更新 README、TODO、第三方声明与 preview.4 说明，明确 Windows x64、完整解压、无需另装运行库及真实机型/干净 Windows 人工验收限制。
5. 本地 Release 测试/构建；独立代码审查。提交推送，等待 main workflow 测试、打包、依赖与启动检查全部通过，才推 preview.4 标签。
6. 等待标签 workflow 发布，下载 GitHub ZIP 和 SHA-256；在本地新目录解压（路径含空格/中文），复测依赖/RAW/SQLite/隐藏启动，并读回 Release 验证附件与说明。

不清空系统回收站，不在本地运行 WindowsIntegration 回收测试。CI 现有完整测试继续执行。合成 RAW 与当前 Windows 环境的检查不能替代真实相机和干净 Windows 人工验收。

## 完成记录

上述六项已于 2026-12-11 完成。preview.3 说明修正、preview.4 构建及发布、正式 Release 包下载／三方 SHA-256 核对／Windows 10 中文空格路径运行／许可与源码归档检查均已完成。结果和剩余人工验收边界见 [preview.4 验收记录](../releases/v0.1.0-preview.4-verification.md)。原 preview.3 标签和附件保持原值。
