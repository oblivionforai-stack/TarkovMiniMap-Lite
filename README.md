# Tarkov MiniMap Lite 1.3

A Windows x64 minimap for Escape from Tarkov. It reads local game logs to switch maps and uses coordinate-bearing screenshot filenames to update position and heading. Quest lookup and item collection work offline.

[Download v1.3.0](https://github.com/oblivionforai-stack/TarkovMiniMap-Lite/releases/tag/v1.3.0)

| Download | Interface |
| --- | --- |
| Simplified-Chinese | Fixed to 简体中文 |
| Multilingual | Simplified Chinese and English. Starts with the Windows display language. Use the tray icon’s **Language / 语言** menu to change it. |

Extract the ZIP, keep the folder together and open `TarkovMiniMapLite.exe`. Select the game's Screenshots and Logs folders from the tray menu if needed. Use borderless window mode. Take a screenshot using the game's screenshot key to update the position. Use **Ctrl+Alt+M** to toggle the overlay and **Ctrl+Alt+Q** for quest lookup.

The language setting is saved in `minimap.ini`. English mode uses the English quest title when provided. Map labels, quest details and item data without translations retain their original text. The two editions share local collection progress.

## 简体中文

从上面的发布页下载并解压。中文版界面固定为简体中文。多语言版首次启动跟随 Windows 显示语言，可以在托盘图标的「语言 / Language」菜单中切换，设置会保存。英文任务名称使用数据中已有的译名，其余缺少译文的数据保留原文。截图和日志目录可通过托盘菜单设置。

地图及标记沿用原项目的离线资料，来源说明见运行包内的《使用说明》。

## 构建与自测

需要 Windows x64、.NET SDK 和 .NET Framework 4.8 开发包。默认构建多语言版。添加 `-p:ChineseOnly=true` 可构建固定简体中文版。分开输出两个版本时可用 `dotnet build -o` 指定各自的目录。

将发布版解压出的 TarkovMiniMap-Lite 文件夹放在与 src、tests 同一层。在此目录打开 PowerShell。

```powershell
dotnet build .\src\MiniMap.csproj -c Release -p:AutomaticallyUseReferenceAssemblyPackages=false
New-Item -ItemType Directory -Force .\scratch | Out-Null
Copy-Item -Path .\TarkovMiniMap-Lite\maps,.\TarkovMiniMap-Lite\*.txt,.\TarkovMiniMap-Lite\*.tsv,.\TarkovMiniMap-Lite\minimap.ini -Destination .\scratch -Recurse -Force
Copy-Item -Path .\src\bin\Release\net48\TarkovMiniMapLite.exe*,.\src\bin\Release\net48\zh-Hans -Destination .\scratch -Recurse -Force
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:exe /out:scratch\Check.exe /r:scratch\TarkovMiniMapLite.exe tests\Check.cs
& .\scratch\Check.exe replay
& .\scratch\Check.exe full
& .\scratch\Check.exe local
& .\scratch\Check.exe idle
```

full 会创建临时截图文件名、模拟日志和实际 WinForms 窗口句柄，使用离屏画布测试。可追加真实截图目录参数，仅检查文件名。local 会读取 scratch 中的配置、真实截图文件名和游戏日志，绘制 local.png。idle 运行 6.1 秒的消息循环。测试输出保存在 scratch 及其随机子目录内。测试期间可能临时显示托盘图标并注册快捷键。

## 自动识别

replay 在临时目录中追加合成的进图记录，不需要运行游戏。测试覆盖未截图自动切换、临时选图、重复确认、分段日志、同图新局、游戏重启、Location 备用识别、无底图、日志截断与分卷、停用和恢复监听、日志写入端不关闭文件的情况。也可以追加一个文本文件参数，其中两行依次为储备站和海岸线的真实场景加载行。

程序只在开启自动切图时监听应用日志。Watchers.cs 中 LogTailer 根据 log_* 目录的会话时间选择最新一场游戏，通过文件变更通知合并读取，额外每两秒检查当前文件是否追加。找不到日志文件时每五秒重查，正常情况下每三十秒复核会话。首次读取最多从文件末尾向前 4 MiB，保留跨读取的未完成行，单行上限 16 KiB。

OverlayForm.cs 通过 SceneNumber 判断新进图事件。相同地图的新一局也会更新。根据日志中的本地时间过滤上一局旧截图。截图只负责坐标与朝向，游戏还没写入场景日志时无法确认自动地图。卡在匹配界面或取消匹配也可能已加载场景，此时只展示预览，不表示实际进入对局。

本机用全部 11 张已有地图各一条实际日志测试，均正确切换。没有打包任何个人日志、截图或游戏标识。其余数据使用原版随附的离线资料。
