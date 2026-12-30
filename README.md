<p align="center">
  <img src="GenshinMusicStudio.WinUI/Assets/app_icon.png" width="144" alt="Genshin Music Studio icon">
</p>

<h1 align="center">Genshin Music Studio</h1>

<p align="center"><b>原神自动弹奏琴谱工作台 · 原神自动演奏 MIDI 生成</b></p>

<p align="center">Windows 原生 AI 扒谱、MIDI 优化与原神琴谱转换工具</p>

<p align="center">把喜欢的歌变成原神里能弹的琴谱：AI 扒谱 → MIDI 优化 → 折叠到风物之诗琴音域 → 输出可直接用于<b>原神自动弹奏 / 自动演奏</b>工具的 MIDI。</p>

<p align="center">
  <a href="https://github.com/Akinome/genshin-music-studio/releases/latest"><img src="https://img.shields.io/github/v/release/Akinome/genshin-music-studio" alt="Release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4" alt=".NET 8">
  <img src="https://img.shields.io/badge/WinUI-3-0F6CBD" alt="WinUI 3">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Akinome/genshin-music-studio" alt="License"></a>
</p>

## 快速开始：exe 在哪里

源码仓库不提交编译产物。第一次使用请在仓库根目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后直接运行：

```text
release\GenshinMusicStudio-win-x64\GenshinMusicStudio.WinUI.exe
```

发布目录根目录只保留启动器、说明和许可证文件，程序、DLL、语言资源和内置模型统一位于 `app` 子目录。
请完整解压，不要单独移动根目录的启动器或删除 `app`。
也可以双击源码根目录的 `启动软件.cmd`；如果还没有发布目录，它会自动构建后再启动。
构建脚本还会生成 `release\GenshinMusicStudio-win-x64.zip`，这就是发布包。

## 功能概览

Genshin Music Studio 是一个 WinUI 3 桌面应用，用于：

- 从 Bilibili、YouTube 等 yt-dlp 支持的网站下载音频
- 在软件内直接搜索 Bilibili 视频（带封面预览），关键词可默认追加「原琴」，选中结果一键扒谱
- **视觉扒谱**：识别原琴演奏视频画面中的 14 / 21 键高亮，直接还原演奏按键为 MIDI，并自动校准音画时间差
- 生成可直接用于原神自动弹奏 / 自动演奏工具的单音琴谱 MIDI（和弦拆琶音、限制在风物之诗琴音域）
- 使用内置 Basic Pitch ONNX 模型进行 AI 扒谱（C# 原生推理，无需 Python）
- 转原神 MIDI 时默认开启「自动移调减少黑键」：整曲先移到最贴近 C 大调的调，再映射到 21 个白键
- 输出 `raw / optimized / genshin` 三份 MIDI
- 对 MIDI 做节拍量化、调性修正、碎片音合并和主旋律提取
- 将结果折叠到原神风物之诗琴音域
- 对比不同模型与人工谱的 Note F1、Onset 和 Pitch 指标
- 管理谱库目录：添加、删除、设为默认谱库，并把 MIDI 迁移到新位置
- 发布包内置 yt-dlp；缺少 yt-dlp 或 ffmpeg 时页面会显示黄色提示条，并在开始链接下载、AI/视觉扒谱或本地音视频处理前弹窗确认一键安装（约 80–100 MB，无需管理员权限）
- 在「设置」页查看 yt-dlp / ffmpeg（含版本号）与内置模型状态，并一键安装或更新工具
- 多语言界面：在「设置」→「语言」可切换简体中文、English、日本語，即时生效并自动保存（不影响编辑页未保存内容）
- 应用内播放：独立播放页，瀑布流和 21 键键盘两种可视化模式
- 21 键键盘模式使用原神游戏采样的 13 种乐器发声，键位随演奏点亮
- 播放页查看 MIDI 在 21 键风物之诗琴上的可播率
- MIDI 编辑页：拖动移动音符、拖右端改时长、全曲时长调整（输入框旁标注单位 `s`，支持 `90`、`1:30`、`1m30s`、`90s` 自动换算）、框选/新建音符、快捷键编辑、滚轮滚动与缩放、按住鼠标中键上下左右平移谱面、可折叠/展开谱面、切换试听音色与带播放线的试听

> AI 扒谱结果取决于音频质量、混音复杂度、模型和参数。项目不承诺所有歌曲都能 100% 还原。

## 原神自动弹奏 / 自动演奏

本工具不是自动弹奏器本身，而是负责把歌**变成自动弹奏器能直接用的琴谱 MIDI**。想要在游戏里自动弹奏，按下面三步走：

1. 在「链接一键处理」页粘贴 Bilibili / YouTube 链接，或选择本地音频、视频、MIDI
2. 跑一次 AI 扒谱 + 转换，得到 `genshin` 目录下的 `歌名_genshin.mid`
3. 把这个 MIDI 喂给你惯用的**原神自动弹奏 / 自动演奏**工具即可

输出的 MIDI 已经按自动弹奏工具的要求处理好：

- **单音**：游戏内一次只能弹一个音，和弦会自动拆成琶音或只保留主旋律
- **琴音域**：所有音符折叠到风物之诗琴音域（默认 C3–B5，可配置）
- **按键间隔**：可设定最短间隔并自动放慢，避免音符过密按不过来
- **标准 MIDI**：单轨 Type 0，兼容绝大多数自动弹奏工具

不需要自动弹奏工具时，应用内也自带播放页，可以直接试听转换结果。

## 界面截图

| 链接一键处理 | 本地文件 |
|---|---|
| ![链接一键处理](docs/images/main.png) | ![本地文件](docs/images/local.png) |

| 播放 | 演奏 |
|---|---|
| ![播放](docs/images/player.png) | ![演奏](docs/images/performance.png) |

| 谱库与模型评估 | 设置 |
|---|---|
| ![谱库](docs/images/library.png) | ![设置](docs/images/environment.png) |

## 应用内 B 站搜索

不用离开软件，在「链接一键处理」页顶部的搜索框输入关键词就能搜 B 站视频，结果列表带封面、UP 主、时长和播放量：

![应用内 B 站搜索](docs/images/bilibili-search.png)

- 勾选「关键词默认加「原琴」」后，搜索会自动拼成 `关键词 原琴`，开关状态会被记住
- 也可以直接粘贴 BV 号或完整链接，会跳过搜索直接使用
- 选中结果后可以「填入链接」，或者点「扒谱选中视频」直接走完整流水线
- 搜索结果按「UP主 - 标题」命名输出，和常见原琴曲库的组织方式一致
- 搜索为原生 C# 实现（含 wbi 签名），只依赖网络，不需要 Python；如果遇到风控可以在下载页复用已有的 cookies.txt

## 视觉扒谱（视频按键识别）

除了听声音的 AI 扒谱，还可以**看画面**扒谱：原琴演奏视频里每次按键都会闪白，软件逐帧检测琴键的高亮变化，直接还原「谁在什么时候按了哪个键」，不经过音高识别，理论上更接近演奏者实际输入。支持标准的 7x3 三排键盘，也支持省略中音排、仅显示高音与低音谱号的 7x2 两排键盘。

- 「链接一键处理」页：点「视觉扒谱（按键识别）」，或在 B 站搜索结果里点「视觉扒谱选中视频」
- 「本地文件」页：选择演奏视频（mp4 / mkv / webm），点「视觉扒谱（视频按键）」
- 输出 `歌名_visual.mid`，音符全部落在 21 键音域内，可直接进谱库、播放页或自动弹奏工具
- 自动提取音频做时间校准：扫描候选时移，选音高确认率最高的偏移（很多演奏视频画面比声音提前约 0.2 秒）
- 键位自动测量：不同录像里键盘会差出几十像素，软件先从画面里定位 7x2 / 7x3 琴键网格，定位失败才回退到 1080p 三排模板
- 原生 C# + OpenCV 实现，不需要 Python 环境；分析耗时取决于视频分辨率、帧率和时长

适用条件与限制：

- 最适合**全屏录制的两排或三排原琴演奏画面**（1080p 最佳，其他 16:9 分辨率按比例缩放定位）
- 键位自动测量覆盖大多数全屏录像；若画面被裁剪、加黑边或键盘被 UI 遮挡导致定位失败，会回退到标准 1080p 三排模板，两排视频在回退后可能识别不到按键
- 30fps 视频下极快连打（间隔小于 33ms）可能漏检
- 音符时长按按键高亮起点到释放帧估算；起音闪光消失后，软件会继续跟踪键体颜色，直到按键真正释放，因此圆号等需要长按的乐器也能保留持续时长；30fps 下单帧高亮约为 0.033s

## AI 扒谱模型

AI 扒谱只保留并内置 **Basic Pitch ONNX**（Spotify 开源复音模型）：

- 直接通过 C# + ONNX Runtime 推理，不需要 Python、PyTorch、TensorFlow 或 uv
- 采用批量窗口推理（Batch=4），并降低了默认最短音符长度限制，减少长音/短音被截断的情况
- Piano Transcription、Demucs、CREPE、librosa pyin 以及 Python 后端已全部移除

黑键处理：Basic Pitch 能识别全部 88 键（含黑键），`raw` 和 `optimized` MIDI 保留原始音高；
原神 21 键乐器只有白键，因此最终 `genshin` MIDI 在「自动移调减少黑键」开启时，会按时长加权在 -6~+5 半音中选择黑键最少的移调量（例如 D 大调整体降 2 个半音变为 C 大调），
再折叠到 C3–B5 并把少量剩余黑键就近吸附到白键。该选项可在下载页/本地页的「转换选项」中关闭。

有完整原琴键盘画面的视频，仍推荐优先使用「视觉扒谱」，直接还原按键。

## 应用内播放

播放页选择 MIDI 文件后可以直接播放，无需自动演奏工具：

- **瀑布流模式**：音符按原神琴音域折叠后从上往下落，底部判定线，正在演奏的音符高亮
- **21 键键盘模式**：原神风物之诗琴的 3×7 圆形键布局，音符接近时接近环缩向键位，到达时键位点亮并按下
- **21 键可播率**：按 BetterGenshinImpact 默认映射口径统计；先按八度折叠到 C3–B5，再判断是否精确命中 21 个琴键音高，显示为 `87.3%（156 / 178 个音符）`
- **13 种原神乐器采样**：风物之诗琴、镜花之琴、镜花之琴(旧版)、老旧的诗琴、悠可琴、跃律琴、谐律键琴、余音、晚风圆号、沃雅妮莎、荒泷·盛世豪鼓、绮筵之鼓、聚聚鼓——每个键位对应原神游戏原音采样，多音自然混音
- 音量与音符力度实时可调，音频选择随应用记住

播放引擎为 NAudio 采样混音（MIT 协议），无额外下载。旋律乐器采样与发声配置来自
[genshin.music](https://github.com/Specy/genshin-music) 项目；荒泷·盛世豪鼓与绮筵之鼓同音，
两者均为 A/L 咔、S/K 咚 的四键布局，并作为两个独立乐器选项提供；
荒泷·盛世豪鼓与聚聚鼓的鼓声已按
[Genshin Impact Instrument SoundFonts](https://github.com/StarryCosmosPiano/Genshin-Impact-Instrument-SoundFont)
收录的原神游戏音频校正（游戏音频版权归米哈游所有）。

### 在原神里自动弹奏

播放页打开「原神内弹奏」后，按键会直接送进游戏窗口（后台模式走投递消息，切到别的窗口也能继续），
并以管理员身份运行本程序。若弹奏途中被对话、菜单、多人界面等打断而退出乐器界面，残留的按键会打到游戏里造成误操作，
因此播放页提供「演奏界面守卫」：

- **自动取样**：播放开始时自动记录右上角「退出」按钮上的 5 个像素作为基准（琴键和背景会随演奏变化，只有这个按钮能判断界面在不在）。请先打开乐器界面再播放
- **自动暂停**：演奏中每 30ms 重新比对这 5 个像素，按钮消失（被 Esc、对话、多人界面等打断退出乐器界面）就暂停播放并松开全部按键，界面恢复后再手动继续
- **自检**：取样时会同时读按钮外侧的背景做对照，取到的和背景太接近就重试，并在状态栏说明原因；重试多次仍失败则本次不启用守卫
- **切换**：切换分辨率、窗口模式或乐器后不用手动重取样，下次播放会自动重新取
- **实现要点**：只读原神窗口自身的设备上下文，不取屏幕 DC（取屏幕 DC 会和 DWM 抢锁，alt+tab 切窗口时整个系统会卡）；窗口被完全遮住或最小化时读到的是空白画面，这种情况按“未知”处理，不当成界面已关闭，所以切窗口不会误暂停

## MIDI 编辑页

编辑页与播放页相互独立，用来精细修改 MIDI 后再保存：

- 切换页面不会丢失当前未保存的编辑内容；确认无误后按 `Ctrl + S` 或点「另存为」保存
- **编辑音符**：左键拖动音符可同时修改开始时间和音高；拖动音符右端修改时长；`Ctrl + 点击` 多选后拖动可整组移动；空白处拖动框选，靠近谱面边缘会自动滚动；点「新建音符」或按 `N` 后点击空白处连续添加
- **视图操作**：滚轮上下滚动；`Shift + 滚轮`（或触控板横向滑动）左右滚动；`Ctrl + 滚轮` 以鼠标位置为中心放大/缩小；按住**鼠标中键拖动**可上下左右平移谱面，不影响音符、选区和播放头
- **大谱面模式**：点「展开谱面」或按 `F11` 收起说明、文件路径、侧栏和底部日志，只保留参数栏；再次点击或按 `F11` 恢复
- **时间与时长**：顶部输入框可直接修改整首 MIDI 的时长，单位 `s` 显示在输入框旁，支持 `90`、`1:30`、`1m30s`、`90s` 等写法并自动换算为秒
- **试听**：点播放后红色播放线移动、谱面跟随滚动；可直接拖动红色播放线跳转位置；播放到末尾自动停止并回到起点
- **音色与键位**：编辑页可切换试听乐器；21 键 / 14 键谱面按对应游戏键位显示按键标识，鼓乐器使用专用键位
- **快捷键**（完整列表见编辑页「快捷键说明」）：`←/→` 左右微调选中音符（`Ctrl` 加速）、`Shift + ←/→` 调整时长、`↑/↓` 升降半音、`Shift + ↑/↓` 升降八度、`Delete` 删除、`Ctrl + A` 全选、`Ctrl + Z` / `Ctrl + Y` 撤销重做、`Esc` 退出新建或清空选择、`Ctrl + O` 打开、`Ctrl + S` 保存

## 三份 MIDI 输出

完整转换会生成：

```text
输出目录/
├── raw/
│   └── 歌名_raw.mid
├── optimized/
│   └── 歌名_optimized.mid
└── genshin/
    └── 歌名_genshin.mid
```

- `raw`：模型原始识别结果
- `optimized`：量化、调性、碎片音和八度修正后的结果
- `genshin`：最终单音、琴音域、最短按键间隔约束后的结果

“仅 AI 扒谱”模式只输出原始 MIDI，不做原神简化。

## 下载使用

前往 [Releases](https://github.com/Akinome/genshin-music-studio/releases/latest) 下载：

```text
GenshinMusicStudio-win-x64.zip
```

解压后：

双击 `GenshinMusicStudio.WinUI.exe` 运行。

```text
GenshinMusicStudio-win-x64/
├── GenshinMusicStudio.WinUI.exe  启动入口
├── README.txt                    使用说明
├── LICENSE                       许可证
├── THIRD_PARTY_NOTICES.md        第三方说明
└── app/                          程序、依赖、语言资源、乐器采样及内置模型
```

基础 ONNX 扒谱不需要 Python，发布包已内置独立版 `yt-dlp`（位于 `app/tools/yt-dlp.exe`）。
`ffmpeg` 不随包分发以控制体积：在「链接一键处理」页缺少 `yt-dlp` 或 `ffmpeg` 时，页面顶部会显示黄色提示条，
点击下载或扒谱前还会弹窗列出缺少的工具并询问是否「立即安装」；在「本地文件」页处理音频/视频前若缺少 `ffmpeg`，
同样会先弹窗确认再下载安装（纯 MIDI 转换不受影响）。也可在「设置」页点击「安装/更新 yt-dlp」「安装/更新 ffmpeg」手动安装。
自动安装的工具放在 `%LOCALAPPDATA%\GenshinMusicStudio\tools`（无需管理员权限），查找优先级高于内置版本和系统 PATH。

## 从源码构建

环境要求：

- Windows 10 1809 或更高版本
- .NET 8 SDK

构建可运行发布目录：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SkipTests
```

构建并启动：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Run
```

生成自包含发布包：

```powershell
powershell -ExecutionPolicy Bypass -File packaging\package_release.ps1
```

输出：

```text
release\GenshinMusicStudio-win-x64\
release\GenshinMusicStudio-win-x64.zip
```

### 自动构建与发布

仓库使用 GitHub Actions 自动构建 Windows x64 发布包并上传到 GitHub Release：

1. 在 `CHANGELOG.md` 中新增与版本号对应的章节，并在开头写一行 `>` 亮点说明作为 Release 标题里的重点更新，再写明新增功能与修复的 Bug。例如：

   ```markdown
   ## v0.5.5 - 2026-12-20

   > 新增某某功能与某某优化

   ### 新增
   ...
   ```

2. 推送版本标签：

   ```powershell
   git tag -a v0.5.4 -m "Release v0.5.4"
   git push origin v0.5.4
   ```

   `Build and Release` 工作流会自动运行测试、构建、校验 SHA256，并创建正式 Release。Release 标题默认使用 `v0.5.5 - 新增某某功能与某某优化` 这种“版本号 + 重点更新”格式；工作流手动运行时填写的 `release_name` 会优先覆盖它。

也可以在 GitHub 仓库的 **Actions → Build and Release → Run workflow** 中手动运行，填写版本号和 Release 说明。若标签不存在，工作流会在当前提交创建并推送标签。

Release 附件包括：

```text
GenshinMusicStudio-win-x64.zip
GenshinMusicStudio-win-x64.zip.sha256
```

本地也可以使用同一套 Builder 脚本。发布到 GitHub 前需要先执行 `gh auth login`：

```powershell
pwsh -ExecutionPolicy Bypass -File packaging\build_release.ps1 `
  -Version v0.5.4 `
  -ReleaseName "v0.5.4 - 视觉扒谱长按识别与播放进度条拖动" `
  -ReleaseNotes "修复播放时间轴、瀑布流渲染和原神内弹奏问题。"
```

只构建、不发布：

```powershell
pwsh -ExecutionPolicy Bypass -File packaging\build_release.ps1 `
  -Version v0.5.4 `
  -SkipRelease
```

发布前检查将要执行的 Git 和 GitHub 命令：

```powershell
pwsh -ExecutionPolicy Bypass -File packaging\build_release.ps1 `
  -Version v0.5.4 `
  -SkipBuild `
  -DryRun
```

## 测试与覆盖率

纯业务逻辑集中在 `GenshinMusicStudio.Core`，包括 MIDI 解析、21 键与乐器布局、主旋律提取、MIDI 写出、B 站 wbi 签名和设置序列化。WinUI、音频设备和 Win32 消息发送属于平台集成层，不计入单元测试覆盖率。

运行测试：

```powershell
dotnet test GenshinMusicStudio.Core.Tests\GenshinMusicStudio.Core.Tests.csproj -c Release
```

检查 80% 行覆盖率门槛：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\check-coverage.ps1
```

脚本使用 Coverlet 生成 Cobertura 报告；当前核心库覆盖率明显高于 80%，门槛不通过时脚本会返回失败。

## 项目结构

```text
根目录\
├── build.ps1                   本地构建、测试和生成 release
├── start.ps1                   启动 release 中的 exe，缺失时自动构建
├── 启动软件.cmd                双击启动入口
├── GenshinMusicStudio.WinUI/   WinUI 3 原生应用
├── GenshinMusicStudio.Core/    可测试的 MIDI、布局、编曲与设置逻辑
├── GenshinMusicStudio.Core.Tests/  xUnit 单元测试与覆盖场景
├── tools/                      MIDI 诊断、视觉扒谱原型与图标生成工具
├── scripts/                    开发辅助脚本
├── samples/                    示例 MIDI
├── packaging/                  Release 打包脚本
├── docs/images/                README 截图
└── release/                    构建生成的 exe、依赖和 zip（不提交到 Git）
```

## 已知限制

- Basic Pitch 当前使用 CPU 推理，无 NVIDIA GPU 加速路径
- 复杂混音、混响重的录音和现场版本更容易识别错误
- 发布包已内置 yt-dlp；ffmpeg 体积较大未内置，可在软件内一键下载安装（也可使用系统已安装的 ffmpeg）

## 关键词

原神自动弹奏 · 原神自动演奏 · 原神自动弹琴 · 原神琴谱 · 原神弹琴脚本 · 风物之诗琴 · 诗琴 · 晚风圆号 · 原神 MIDI 转换 · 音频转琴谱 · AI 扒谱 · B 站视频转 MIDI · MIDI 转原神 · Genshin Impact lyre · genshin autoplay

## 许可证与致谢

本项目使用 GPL-3.0 许可证。

- Basic Pitch：Spotify，Apache-2.0
- BetterGI：UI 结构与视觉风格参考，GPL-3.0

更多信息见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
