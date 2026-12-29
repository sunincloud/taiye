<p align="center"><img src="taiye-icon.png" alt="太爷搜题" width="112"></p>

# 太爷搜题

一款适用于 Windows 和 Linux 的桌面拍题工具。拍下题目、导入图片，或直接输入文字，就能在同一窗口里看解题步骤、追问和回顾历史。

**[下载最新版本](https://github.com/sunincloud/taiye-logo/releases/latest)** · [全部版本](https://github.com/sunincloud/taiye-logo/releases)

## 第一次使用

1. 在 Releases 下载适合自己系统的文件。两个版本都自带 .NET 运行时，无需另外安装 SDK。
   - **Windows x64**：下载 `Taiye.exe`，双击启动。
   - **Linux x64**：下载 `Taiye`，在下载目录执行 `chmod +x Taiye && ./Taiye`。需要 X11 或 XWayland 桌面及中文字体。
2. 打开 **设置 → 模型与服务**，选择 ChatGPT（OpenAI）、DeepSeek、Gemini 或自定义服务。官方服务已填好地址，自定义服务需要填写兼容 OpenAI 的 HTTPS 基础地址。填写对应服务的 API Key。
3. 点击 **模型列表** 搜索并选择模型，或直接输入完整的模型 ID。点击 **完成**。拍题请选择支持图片输入的模型。

在输入框右侧点击模型名称可查看当前推理配置。再次点击弹层内的模型名称可切换模型。设置页的 **测试连接** 只读取模型列表。

服务提供档位、预算范围或运行模式时，应用按模型声明展示可用选项。模型列表没有这些信息时，应用会尝试读取模型详情。无法确认能力时使用服务默认值。拖动轨道可预览设置，松手时提交选项，点击右上角重置图标恢复默认。

自定义服务会在基础地址后追加 `/models` 和 `/chat/completions`。Gemini 使用 Google 的模型列表接口和 OpenAI 兼容聊天接口。界面输入的密钥和自定义地址只在本次运行中生效。

在 **设置 → 外观** 中选择浅色或深色主题，并设置强调色。支持色板和 `#RRGGBB` 输入，点击 **完成** 保存，取消会恢复之前的外观。

## 拍题和追问

- 用快门拍照，或通过回形针导入一张图片。发送前可以预览、移除图片。
- 按 `Enter` 发送，`Shift + Enter` 换行，`Ctrl + N` 新建对话。可停止生成、复制答案或重试最后一次回答。
- 停止生成时会恢复原题和图片。如果已经开始编辑下一题，可用 **切换草稿** 找回新内容。
- 回答支持 Markdown 和常见 LaTeX 公式。历史记录可搜索、置顶、重命名和删除。
- 历史、相机和解题栏可以独立收起；收起相机栏会释放摄像头。

## 隐私与本地存储

- 相机预览不会自动上传。发送时，当前对话的文字和图片会发给你选择的服务。重新打开历史并追问时，旧内容也可能发往当前服务。
- 在公共电脑上建议关闭历史保存，离开前清空已有记录。记录与偏好以明文保存在 Windows 的 `D:\太爷` 或 Linux 系统临时目录下的 `taiye-<用户编号>`。目录不可用时仅使用内存。
- 如果历史文件损坏，下次保存时会先在同一目录备份原文件，文件名为 `history.json.corrupt.<编号>.bak`。**清空记录** 会同时删除这些备份。
- 程序也支持读取可执行文件旁的 `文本文件.txt`（`api:`、`key:` 各一行）。该文件为明文，请勿分享、提交或随应用分发。优先使用界面临时输入。

## 从源码构建

需要 .NET 10 SDK 和可用的 NuGet 源。界面基于 Avalonia；相机使用 FlashCap，公式渲染使用 CSharpMath 和 SkiaSharp。推理轨道星尘与弹簧曲线源自 Magic UI Particles 与 Motion，完整授权说明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

```bash
git clone https://github.com/sunincloud/taiye-logo.git
cd taiye-logo
source ./dev-env.sh
dotnet run --project Desktop
```

在 Bash 中执行离线功能测试和单文件发布：

```bash
source ./dev-env.sh
for part in AI Camera Storage Settings Ui; do
  dotnet run --project "Tests/$part" || exit 1
done
bash publish.sh linux-x64 win-x64
```

产物位于 `dist/linux-x64/` 和 `dist/win-x64/`。Windows 可直接执行 `发布Windows.cmd`。构建过程不需要服务凭据。

## 仓库内容

| 目录 | 内容 |
| --- | --- |
| `Desktop/` | 桌面界面、设置、公式显示与内嵌图片 |
| `AI/` | 模型列表、请求与流式回答 |
| `Camera/` | 摄像头采集 |
| `Storage/` | 历史记录与本地存储 |
| `Tests/` | 模块测试及界面回归测试 |

品牌素材：[透明底标志](taiye-light.png) · [独立图标](taiye-icon.png) · [白底标志](taiye-white.png) · [原图](original.png)
