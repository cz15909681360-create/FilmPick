---
name: verify-filmpick
description: 在 Windows x64 验证 FilmPick 单文件版的视频缩略图、浏览、分级、LUT 和归档回归。
---

## Launch
在仓库根目录使用 PowerShell、.NET 10 SDK、Python 3 和带 libx265 的 FFmpeg。已有本次构建成品时跳过构建，否则运行 `./build.ps1 -Test -SingleExe`。每次验证使用新证据目录，脚本逐次运行真实缩略图进程，收到完整首张图片才算可用。

## Doctor
`(Get-Item ../artifacts/FilmPick-1.9.0-win-x64.exe).VersionInfo.ProductVersion` 应为 1.9.0 开头。确认 `ffmpeg -encoders | Select-String libx265` 有输出。

## Drive
运行 `python .cursor/skills/verify-filmpick/probe.py`。按 [功能表](features/README.md) 分开核对其余路径。交互自检需要用户明确授权，只用隔离样本。

## Evidence
保留 ../artifacts/verify-*/ 下的样本和 JSON，核对请求、返回尺寸、像素差异和 EXE 摘要。人工验证另记操作前后界面、源文件和目标摘要。缩略图通过不能证明 GPU 播放正常。

## Cleanup
脚本关闭管道并等待子进程退出，超时仅结束自身子进程，无常驻服务。检查证据仍可读。手动测试只关闭本次实例，保留样本与报告。
