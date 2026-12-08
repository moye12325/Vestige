# 自动化回归基线实施计划

目标：为目录扫描与 SQLite 审片状态建立可在 Windows 本地和 CI 重复运行的测试，作为后续照片分组、迁移的保护。

设计：独立的 `tests/Vestige.Tests` 项目直接引用应用程序集，通过 `InternalsVisibleTo` 访问内部库代码。`ReviewStore` 保留默认数据库路径，增加显式路径构造函数；所有存储测试使用独立临时数据库，清理时只关闭该数据库的连接池。

约束：保持 .NET 10 / Windows；不访问用户审片数据库；不复制库实现；不改变照片身份、UI 和数据库结构；不把目录扫描测试称为图片解码或性能验收。当前工作区已独立，继续在现有分支执行。

- [x] 建立 MSTest 项目和临时目录辅助类，先写显式路径持久化测试，记录构造函数缺失的失败，再实现最小可测试性调整。
- [x] 覆盖首次加载、浏览位置更新、状态持久化与清除、文件夹和文件身份隔离、批量冲突回滚、跨实例状态冲突。
- [x] 覆盖递归扫描、格式大小写、排序、元数据、目录链接跳过、取消和目录不存在；测试数据只验证扫描，不验证解码。
- [x] 将 Release 测试无条件接入 Windows workflow，覆盖 PR、main、手动打包和标签发布；更新 README 与功能清单。
- [x] 执行 Release 测试和应用构建，检查 diff、临时文件清理及工作区状态，记录结果。

验收命令：

```powershell
dotnet test tests/Vestige.Tests/Vestige.Tests.csproj --configuration Release
dotnet build src/Vestige/Vestige.csproj --configuration Release
git diff --check
```

本次不处理：JPG/ARW 分组、标记迁移、后台写入、导入回收和真实相机性能验收。

验证记录（2026-12-09）：

- Release 测试：32 通过，0 失败，0 跳过。
- 应用 Release 构建：0 警告，0 错误。
- 显式数据库路径入口：先确认缺失入口导致测试断言失败，再加入构造函数并通过。
- 事务回滚反向验证：临时在冲突时提交事务，回滚测试失败；已恢复源代码。
- 目录链接反向验证：临时允许枚举目录链接，扫描测试失败；已恢复源代码。
- 测试临时目录已清理；未读写个人审片数据库。
- CI 配置已接入，本轮未触发远程 GitHub Actions。