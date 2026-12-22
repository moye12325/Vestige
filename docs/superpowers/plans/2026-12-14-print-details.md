# 实拍装裱精修实施计划

目标是让玻璃、卡纸、参数和署名在大图和缩略图上都能衬托作品。沿用 WPF 的源像素布局与同一套预览、导出路径。保留原片、用户字体、原色 PNG、无标识文字回退和零悬浮设置。个人素材只在本地打样。

- [x] 在 `tests/Vestige.Tests/PrintDetailTests.cs` 先为边光、接触阴影与环境阴影、内框与纸纹、参数间距、宽标识和签名增加像素测试。运行 `dotnet test tests/Vestige.Tests -c Release --filter FullyQualifiedName~PrintDetailTests` 确认旧行为。
- [x] 在 `src/Vestige/Imaging/FrameEffects.cs` 分离玻璃的反射、环境阴影和接触阴影。用可重复纸纹、内沿与斜面形成卡纸厚度。用黑白底、圆角和横竖幅验证。
- [x] 在 `src/Vestige/Imaging/FramePhoto.cs` 与 `src/Vestige/Imaging/CameraPlate.cs` 测量分组参数，保留长镜头折行，平衡宽标识与机身。用本地品牌缓存对比白底与玻璃。
- [x] 在 `src/Vestige/Imaging/FrameRenderer.cs` 区分展签和独立签名的落款，按透明度保留笔锋。以 `dotnet test tests/Vestige.Tests -c Release --filter "TestCategory!=WindowsIntegration&TestCategory!=MaskBenchmark"` 验证两分支。
- [ ] 用 `tools/FrameProof/Run.ps1` 检查实拍导出，用同四张作品复核八份成片。单向合入实验分支，独立发布到本机，用 `tools/verify-windows-package.ps1` 验证。
