# Tarkov MiniMap Lite

《逃离塔科夫》的 Windows 离线小地图。读取本地游戏日志自动切图，按游戏内截图键更新位置和朝向。内置**任务搜索**、地图任务点和物品收集进度。

## 下载 Windows 版

需要 Windows x64 和 .NET Framework 4.8。

| 版本 | 界面 | 下载 |
| --- | --- | --- |
| 简体中文版 | 固定简体中文 | [中文版 ZIP](https://github.com/oblivionforai-stack/TarkovMiniMap-Lite/releases/download/v1.3.0/TarkovMiniMap-Lite-v1.3.0-Windows-x64-Simplified-Chinese.zip) |
| 多语言版 | 简体中文 / English，默认跟随 Windows 显示语言 | [多语言版 ZIP](https://github.com/oblivionforai-stack/TarkovMiniMap-Lite/releases/download/v1.3.0/TarkovMiniMap-Lite-v1.3.0-Windows-x64-Multilingual.zip) |

两个下载包都在 [v1.3.0 发布页](https://github.com/oblivionforai-stack/TarkovMiniMap-Lite/releases/tag/v1.3.0)。

## 功能

- **小地图与全图浏览**。游戏日志写入新场景时自动切图。支持缩放、拖动、查看地名和撤离点，也可以手动选图。
- **离线任务搜索**。按 **Ctrl+Alt+Q** 打开任务查询。支持按中英文任务名搜索，按当前地图筛选，查看目标、所需物品和前置任务。有固定点位的任务可以在地图上标出。
- **物品收集**。跟踪任务和藏身处需求，可以筛选战局中找到（FIR）的物品。两个版本共享本地收集进度。
- **语言切换**。多语言版可在托盘的「语言 / Language」菜单中切换，选择保存在 `minimap.ini`。英文模式会优先显示已有的英文任务名，未翻译的数据保留原文。

## 快速开始

1. 解压整个 ZIP，双击 `TarkovMiniMapLite.exe`。若旧版仍在运行，先从托盘退出旧版。
2. 在游戏中使用无边框窗口。如果程序未找到目录，从托盘的「文件夹设置」选择游戏的 Screenshots 和 Logs 文件夹。
3. 进图时会尝试自动切图。按游戏自己的截图键更新位置和朝向。按 **Ctrl+Alt+M** 显示或隐藏小地图。

离线任务搜索的任务资料来自 [EFTarkov.com](https://www.eftarkov.com/)。地图和标记的来源说明见运行包内的《使用说明》。

## English

An offline Windows minimap for Escape from Tarkov with automatic map switching from local game logs, position and heading updates from in-game screenshot filenames, **offline quest search**, quest map markers, and item collection tracking.

Download the [multilingual edition](https://github.com/oblivionforai-stack/TarkovMiniMap-Lite/releases/download/v1.3.0/TarkovMiniMap-Lite-v1.3.0-Windows-x64-Multilingual.zip), extract the full folder, and run `TarkovMiniMapLite.exe`. Use borderless window mode and select the game's Screenshots and Logs folders from the tray menu if needed. Press **Ctrl+Alt+Q** for quest search or **Ctrl+Alt+M** to toggle the overlay. Use **Language / 语言** in the tray menu to change the interface language. Data without translations is shown in its original language. Quest data comes from [EFTarkov.com](https://www.eftarkov.com/).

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
