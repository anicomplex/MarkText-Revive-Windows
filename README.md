<p align="center"><img src="docs/images/icon.svg" alt="" width="96" height="96"></p>

<h1 align="center">MarkText Revive</h1>

<p align="center"><b>Windows 原生的 Markdown 编辑器，使用 C# 和 WPF 编写</b><br><a href="README.en.md">English</a> · <a href="docs/guide.zh-CN.md">用户指南</a> · <a href="CHANGELOG.md">更新日志</a></p>

MarkText Revive 由 [MarkText](https://github.com/marktext/marktext) 重写而来。它保留了原版的所见即所得编辑、界面、主题和快捷键，但不含 Electron、WebView2 或其他浏览器内核，处理大段文字和长文档要快得多。

![浅色主题](docs/images/light.png)

<details>
<summary>深色主题</summary>

![深色主题](docs/images/one-dark.png)

</details>

## 比原版快多少

粘贴一段文字，到它显示出来所用的时间。两边都是刚启动后的第一次粘贴：

| 粘贴的内容 | 原版 MarkText | MarkText Revive | 快多少 |
| --- | ---: | ---: | ---: |
| 综合 Markdown，1 万字符 | 292 ms | 19.9 ms | 约 15 倍 |
| 中文文本，10 万字符 | 629 ms | 18.4 ms | 约 34 倍 |
| 综合 Markdown，10 万字符 | 4.8 秒 | 35.2 ms | 约 137 倍 |
| 含大量公式，10 万字符 | 8.1 秒 | 16.9 ms | 约 480 倍 |
| 英文文本，100 万字符 | 5.3 秒 | 28.9 ms | 约 180 倍 |
| 一张大表格，100 万字符 | 14.2 秒 | 159 ms | 约 89 倍 |
| 中文文本，100 万字符 | 60 秒内未完成 | 35.8 ms | — |
| 代码块，10 万字符 | 43 ms | 36.6 ms | 相差不大 |
| 代码块，1 万字符 | **27 ms** | 37.5 ms | 原版更快 |

在长文档里打字，每按一次键所用的时间（中位数）：

| 文档 | 原版 MarkText | MarkText Revive |
| --- | ---: | ---: |
| 中英混排，10 万字符 | 46 ms | 2.3 ms |
| 一张大表格，10 万字符 | 65 ms | 2.8 ms |
| 单行长文本，100 万字符 | 5.3 秒 | 7.0 ms |

原版的按键时间包含等待下一次屏幕刷新，最多约 16 ms，所以几十毫秒以内的差距没有表中看起来那么大。

其他实测结果（没有测量原版的对应项目，不作比较）：启动 427 ms，空闲内存 137 MB；打开 1 MB 文件 376 ms 后可编辑，10 MB 文件 955 ms 后可编辑。

> 以上数字来自 GitHub Actions 的虚拟机（Windows Server 2025，4 核，无显卡），不是在 Windows 11 电脑上测得的，处理器不同结果也会不同。全部数据、测量方法和没有达到的目标见 [PERFORMANCE.md](PERFORMANCE.md)。

## 比原版多了什么

- **Typora 主题**：直接导入为 Typora 制作的 `.css` 主题。
- **历史版本**：每次保存留下一份旧版本，可以比较和恢复，只存在本机。
- **导出更多格式**：Word、OpenDocument、RTF、EPUB、LaTeX、reStructuredText、Org、MediaWiki 和 Textile 都是内置的，不需要安装 Pandoc。
- **导出长图**：把整篇文档存成 PNG。
- **导出预设**：保存常用的导出设置，一键导出。
- **正文目录**：`[TOC]` 显示为可点击、随标题更新的目录。
- **公式引用**：支持 `\label`、`\ref` 和 `\eqref`，公式编号在整篇文档中递增。
- **智能标点**：输入时自动转换弯引号、破折号和省略号，默认关闭。
- **Mica 背景**：标题栏和侧栏透出桌面壁纸的颜色（Windows 11 22H2 及以上）。
- **标题栏**：图钉按钮让窗口总在最前；可选显示完整路径、只显示文件名或自动。

还有几处做法不同：

- **不改动你没编辑的内容**：保存后，没有编辑过的部分逐字节不变。原版会重写整篇文档。
- **默认不联网**：远程图片和 PlantUML 图表要点击后才加载。

## 与原版相比还缺什么

- 只支持 Windows，没有 macOS 和 Linux 版本。
- 自定义 CSS 只识别颜色变量；HTML 预览只支持常见的元素和样式。
- Vega-Lite 图表不支持地图和 `data.url`；Mermaid 图表的外观与原版不完全相同。
- 没有浏览器开发者工具。

逐项对照见 [FEATURE_PARITY.md](FEATURE_PARITY.md)。

## 安装

**[下载最新版本](https://github.com/anicomplex/MarkText-Revive-Windows/releases/latest)**：安装版 `MarkText-Revive-Setup-x64.exe`，或解压即用的便携版 `MarkText-Revive-Portable-x64.zip`。

适用于 Windows 11 x64，也有 ARM64 版本。不需要管理员权限，也不用另装 .NET，可以与原版同时安装。首次启动时会读取原版的设置和快捷键，不改动原版的文件。

程序还没有代码签名，Windows 可能提示“未知发布者”。

## 从源代码构建

需要 .NET 10 SDK；制作安装程序另需 [NSIS](https://nsis.sourceforge.io)。

```powershell
dotnet run --project src/MarkText.Revive
dotnet test tests/MarkText.Revive.Tests
pwsh packaging/windows/build.ps1 -Arch x64     # 结果在 artifacts/
```

代码结构见 [ARCHITECTURE.md](ARCHITECTURE.md)，计划见 [ROADMAP.md](ROADMAP.md)。

## 致谢与许可

- 原项目：[marktext/marktext](https://github.com/marktext/marktext)，作者 Luo Ran 与 MarkText 贡献者。`marktext/` 文件夹中的主题、翻译、默认设置和字体取自原版，未作改动。
- MarkText Revive 作者：[anicomplex](https://github.com/anicomplex)。

[MIT 许可证](LICENSE)。用到的其他作品见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
