# 导入与列表

## Sub-features
导入与列表

## How to get to it (user POV)
打开目录或拖入文件，切换列表、缩略图、胶片带和图库。

## 离屏检查
在仓库根目录运行 `dotnet run --project FilmPick.WorkspaceTests -c Release -- ../artifacts`。该测试只在内存中加载 WPF 布局，使用独立输出目录。带播放器及元数据组件的扩展检查需要本地构建的 support 目录，以及合成的 HEVC_00.mov、HEVC_00.LRF、H264_00.mp4、avc-intra.MXF。

```powershell
$support = (Get-ChildItem ../artifacts/FilmPick-stage-*/support -Directory | Where-Object { (Test-Path (Join-Path $_.FullName 'libmpv-2.dll')) -and (Test-Path (Join-Path $_.FullName 'metadata/exiftool.exe')) } | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
if (!$support) { throw '未找到本地构建的 support 目录' }
dotnet run --project FilmPick.WorkspaceTests -c Release "-p:FilmPickSupport=$support" -- ../artifacts ../artifacts/fp2-fixtures
```

检查输出末行 `PASS: workspace`，同时查看新目录中的 gallery、compact、list、strip 和 video 图片。基础检查不要求视频。检查实际键鼠输入和硬件视频播放需另行验证。

## Driving it with PowerShell and FilmPick
在隔离目录放入 30 个视频，连续按下方向键 ↓，再滚动列表等待索引结束。核对选中项高度、滚动位置与队尾。

## Gotchas
需要超过一屏，筛选为空时另测。用滚轮手动横滚，确认索引更新不拉回当前素材，下次切片恢复跟随。播放中切换三种预览布局，核对播放时间、代理和 LUT。进入图库应停止播放，返回同一条视频应恢复播放位置。对照 Ctrl 点选、Shift 连选、Ctrl+A、取消选择和筛选后批量修改的实际范围，检查搜索框内 Ctrl+A 保留文字选择功能。
