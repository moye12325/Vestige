# 6B · Photoshop 交接

## 从审片交给 Photoshop

网格中使用「文件 → 用 Photoshop 打开…」。大图与并排比较中使用右上角「Photoshop…」。并排时先点希望处理的一侧，再检查窗口中显示的文件路径。只有点击最终确认按钮才会启动外部程序。

| 当前状态 | 交接目标 |
| --- | --- |
| 网格无勾选 | 当前项 |
| 网格只勾选一张 | 勾选项优先 |
| 网格勾选多张、无目标 | 禁用 |
| 单张大图 | 正在看的大图，忽略网格勾选 |
| 并排对比 | 当前活动侧，未确定活动侧时禁用 |
| 扫描、回收或已有交接窗口 | 禁用 |

目标限 `.jpg` 和 `.jpeg`，不要求标记为保留。直接选中的 RAW、PNG 等不参与 6B。交接窗口默认不选文件，路径可复制。对应 RAW 仅在同目录、同主名、不区分大小写且 JPG 和 RAW 双向唯一时可选。复用 `RawFileAssociations` 和 `RawFormats`，不依赖是否开启 RAW 审查。缺失、歧义或无法读取 RAW 时仍可明确选择 JPG。

## 用户确认和配置

1. 选择「当前 JPG」或「对应 RAW」，核对完整路径。
2. 首次使用时点「选择程序…」，选择可信的本机 Adobe 安装目录中的 `Photoshop.exe`。以后可用相同按钮更换。窗口不会自动搜索或试运行。
3. 点击「用 Photoshop 打开」才开始验证与启动。确认前取消或关闭不会启动或保存。确认后锁定控件直至启动调用结束，防止重复操作。若文件发生变化，关闭窗口，重新扫描后再核对。若程序路径失效，重新选择安装目录中的程序后重试。
4. 成功创建进程后仅将程序路径保存为 `%LOCALAPPDATA%\Vestige\photoshop.path`。删除此文件可重置配置。配置损坏时可重新指定。保存失败时提示程序已启动，并只允许关闭，防止误重试。

## 校验与边界

- 程序路径必须是本机固定盘或可移动盘上的规范绝对路径，文件名必须为 `Photoshop.exe`。拒绝 UNC、映射网络盘、设备路径、快捷方式、命令参数串、通配符及重解析点。配置文件中的路径也要在每次启动前校验。
- 通过 Windows `WinVerifyTrust` 验证 Authenticode，使用缓存检索标志，不进行实时在线吊销查询。从已验证的签名链取发布者，接受 `Adobe Inc.` 或 `Adobe Systems Incorporated`。同时要求原始文件名为 `Photoshop.exe`，产品名为 `Adobe Photoshop` 或其后带空格和版本等后缀，忽略注册商标符号。校验失败时拒绝启动。此规则依赖 Windows 本机信任环境，可能拒绝元数据不同的合法版本。请使用可信安装目录，本功能不审计 Photoshop 的插件或依赖库。
- 进入窗口时比对审片目录中的 JPG 长度与修改时间。确认前后复用 `KeptRawFiles` 检查目录和文件身份，启动时持有程序与选定文件的只读句柄。选择 RAW 还要重新确认 JPG 身份及双向唯一性。失败时不切换文件，也不会退回其他程序。
- `UseShellExecute = false`，工作目录为程序所在目录。通过 `ProcessStartInfo.ArgumentList` 只传一个完整图片路径。交接原文件，不复制、不改写、不改变审片决定。建议在 Photoshop 中另存副本。进程启动后会释放句柄，无法保证外部应用稍后读取时文件仍然未变，也无法判断 Photoshop 或 Camera Raw 是否成功解码。

## 专属测试

```powershell
& "$HOME/.dotnet/dotnet.exe" test tests/Vestige.Tests/Vestige.Tests.csproj --no-restore --filter 'FullyQualifiedName~Vestige.Tests.Photoshop&TestCategory!=WindowsIntegration'
```

`PhotoshopHandoffTests` 覆盖目标选择、双向唯一、同名替换和完整参数。`PhotoshopLauncherTests` 覆盖路径限制、伪程序拒绝、发布者与产品信息、启动期间的程序文件锁。`PhotoshopWindowTests` 在 STA 线程驱动未显示的窗口，覆盖显式确认、取消、配置回读、失败重试及保存失败。

测试只使用临时构造文件和启动替身，未经真实 Photoshop、真实照片或主窗口入口端到端验证。实际安装版本的签名与产品信息兼容性、Camera Raw 处理结果需另行验收。
