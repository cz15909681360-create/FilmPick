---
name: verify-filmpick
description: 在 Windows x64 验证 FilmPick 单文件版的视频缩略图、浏览、分级、LUT 和归档回归。
---

## Launch
在仓库根目录使用 PowerShell、.NET 10 SDK、Python 3 和带 libx265 的 FFmpeg。已有本次构建成品时跳过构建，否则运行 `./build.ps1 -Test -SingleExe`。每次验证使用新证据目录，脚本逐次运行真实缩略图进程，收到完整首张图片才算可用。

## Doctor
`(Get-Item ../artifacts/FilmPick-2.0.0-win-x64.exe).VersionInfo.ProductVersion` 应为 2.0.0 开头。确认 `ffmpeg -encoders | Select-String libx265` 有输出。

## Drive
运行 `python .cursor/skills/verify-filmpick/probe.py`。按 [功能表](features/README.md) 分开核对其余路径。交互自检需要用户明确授权，只用隔离样本。

## Windows 界面自检

仅在当前任务获得界面操作授权后执行。窗口会置顶。用相同样片的独立副本，禁止在个人素材上运行。以下从仓库根目录启动，先把合成样片放在 ../artifacts/fixtures 下。浏览检查需要 PHOTO_00.jpg、PHOTO_01.jpg、RAW_D2H.NEF、HEVC_00.mov 和同名 LRF，加入 avc-intra.MXF 可覆盖 MXF。基准测试另备照片、HEVC 和 H264 各一红一绿，按前缀编号 00、01，代理用蓝色。缺少样本须报告。

```powershell
$exe = (Resolve-Path ../artifacts/FilmPick-2.0.0-win-x64.exe).Path
$fixtures = (Resolve-Path ../artifacts/fixtures).Path
$out = New-Item -ItemType Directory ("../artifacts/verify-" + [guid]::NewGuid())
& $exe --check-browse $fixtures "$($out.FullName)\browse.txt" | Out-Null
Get-Content "$out/browse.txt"
```

等待 PASS 并核对 bench-state 中的侧栏、胶片带、小窗口和最大化截图。用不同新输出目录运行 --benchmark 及 --check-picker 替换 --check-browse，分别检查 JSON 中没有 error 及所选目录或 cancelled。每个实例占用对应 bench-state 锁，不共享测试状态。退出后保留证据。自检直接调用部分事件处理器，另需通过真实按钮、焦点及快捷键验证用户路径。

## Evidence
保留 ../artifacts/verify-*/ 下的样本和 JSON，核对请求、返回尺寸、像素差异和 EXE 摘要。人工验证另记操作前后界面、源文件和目标摘要。缩略图通过不能证明 GPU 播放正常。

## Cleanup
脚本关闭管道并等待子进程退出，超时仅结束自身子进程，无常驻服务。检查证据仍可读。手动测试只关闭本次实例，保留样本与报告。
