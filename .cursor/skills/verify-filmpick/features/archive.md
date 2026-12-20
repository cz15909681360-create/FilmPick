# 复制归档

## Sub-features
复制归档

## How to get to it (user POV)
标记后预览归档并执行。

## Driving it with PowerShell and FilmPick
运行 ./build.ps1 -Test 检查锁定、重试和硬链接。另用两组副本在进度窗中停止，验证首组完整、第二组未写入和源摘要一致。

## Gotchas
硬链接用 NTFS 同卷，文件过小时来不及停止。
