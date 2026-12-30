# Vestige 产品官网 / Product site

[简体中文](https://moye12325.github.io/Vestige/) · [English](https://moye12325.github.io/Vestige/en.html) · [发布流程](../.github/workflows/site.yml)

## 预览与测试 / Preview and test

从仓库根目录运行。构建只使用 Node.js 内置模块，推荐 Node 22；测试另需 Chrome 和锁定的 `playwright-core`。不调用桌面项目、不读照片目录。预览只提供独立构建产物。

```sh
node site/build.mjs
python -m http.server 8080 --bind 127.0.0.1 --directory dist/public
```

Open `http://127.0.0.1:8080/Vestige/` or `http://127.0.0.1:8080/Vestige/en.html`. In a second terminal:

```sh
cd site
npm ci --ignore-scripts
npm test
```

`SITE_URL` 可设为以 `/` 结尾的已部署站点根地址；截图输出到 `dist/screens-lab/`。测试覆盖 320、390、768、1024、1440 CSS 像素双语页面、导航、相册、演示、截图弹窗、FAQ、复制、下载地址与控制台。无头静音，复制只比对页面内替身读写的两行命令，不授予或修改系统剪贴板。上线后另行核对真实 ZIP 与 `.sha256`，不能只看链接。没有实物手机、Safari 或干净 Windows 的验收结论。

## 维护 / Maintenance

- `index.html` 和 `en.html` 为直接交付的两份静态页面，改动一起评审；共用 `style.css` 和 `site.js`。部署路径变化时同步 canonical、hreflang、OG、两份 README 和测试。资源始终使用相对路径。
- 新版先核实 [current.txt](../docs/releases/current.txt)、标签构建、附件、预发布状态和实验范围；同时更新两页版本、下载和校验命令、README，重跑测试。避免把尚未上传的包提前作为下载目标。构建会拒绝与当前版本不匹配的下载入口。
- [素材及实录方法](../docs/设计草图/素材说明.md) · [合成实测与原始数据](../docs/验收/千张连续初筛.md)。换样片须确认公开权限，隐去路径及元数据。站点按需播放 WebP 帧，README 另有 [15 秒 GIF](demo.gif)。英文工作流四图取自 `docs/设计草图/guide-*-en.webp`，由 `build.mjs` 显式列出，调整时同步检查 `en.html`、站点工作流与弹窗测试。[社交图](assets/social.jpg)同时供两页 OG 使用；仓库预览另在 GitHub Settings → General → Social preview 上传，不随 Pages 更新。
- PR 只验证；目标仓库 main 的站点变更验证后发布 `dist/public/Vestige/`，不发布仓库根目录、开发脚本或测试数据。设置 Pages 来源为 GitHub Actions。失败时查 Product site 日志，在 main 手动重跑；需回退时用 PR 撤回站点变更并复测。Windows CI 独立。

- 相机检索表由 [cameras.json](cameras.json) 在构建时写入双语页面；无 JS 仍可浏览。只列有[公开样片全流程证据](../docs/验收/真实RAW验收矩阵.md)的记录，字段依次是品牌、机型、扩展名、raw.pixls.us ID、全尺寸导出大小。使用清单中许可明确的样片，不要上传私人原片。更新时核对版本与两页文字、测试断言。未通过或仅部分测试记录留在原矩阵，并说明限制；[相机反馈](../.github/ISSUE_TEMPLATE/camera.yml)不是实测证明。
