<p align="center"><img src="taiye-icon.png" alt="太爷搜题" width="112"></p>

# 太爷搜题

一款适用于 Windows 和 Linux 的桌面拍题工具。拍下题目、导入图片，或直接输入文字，就能在同一窗口里看解题步骤、追问和回顾历史。

**[下载最新版本](https://github.com/sunincloud/taiye-logo/releases/latest)** · [全部版本](https://github.com/sunincloud/taiye-logo/releases)

## 第一次使用

1. 在 Releases 下载适合自己系统的文件。两个版本都自带 .NET 运行时，无需另外安装 SDK。
   - **Windows x64**：下载 `Taiye.exe`，双击启动。
   - **Linux x64**：下载 `Taiye`，在下载目录执行 `chmod +x Taiye && ./Taiye`。需要 X11 或 XWayland 桌面及中文字体。
2. 打开 **设置 → 模型**，填写自己的 HTTPS 服务基础地址和 API Key，点击 **完成**。界面里填写的凭据只在本次运行中生效。
3. 选择服务实际提供的模型。先发一道文字题确认连接正常；拍题请选择支持图片输入的模型。

本项目不提供服务地址、密钥或调用额度。服务需兼容 OpenAI Chat Completions 格式，程序会在基础地址后追加 `/models` 和 `/chat/completions`，不用重复填写这些路径。若服务不支持 `reasoning_effort`，可在模型设置中关闭思考强度参数后重试。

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

需要 .NET 10 SDK 和可用的 NuGet 源。界面基于 Avalonia；相机使用 FlashCap，公式渲染使用 CSharpMath 和 SkiaSharp。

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
