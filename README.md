<p align="center">
  <img src="GenshinMusicStudio.WinUI/Assets/app_icon.png" width="144" alt="Genshin Music Studio icon">
</p>

<h1 align="center">Genshin Music Studio</h1>

<p align="center"><b>原神自动弹奏琴谱工作台 · 原神自动演奏 MIDI 生成</b></p>

<p align="center">Windows 原生 AI 扒谱、视觉扒谱、MIDI 编辑与原神琴谱转换工具</p>

<p align="center">把喜欢的歌变成原神里能弹的琴谱：AI 扒谱 / 视觉扒谱 → MIDI 优化与编辑 → 折叠到风物之诗琴音域 → 输出可直接用于<b>原神自动弹奏 / 自动演奏</b>工具的 MIDI。</p>

<p align="center">
  <a href="https://github.com/Akinome/genshin-music-studio/releases/latest"><img src="https://img.shields.io/github/v/release/Akinome/genshin-music-studio" alt="Release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4" alt=".NET 8">
  <img src="https://img.shields.io/badge/WinUI-3-0F6CBD" alt="WinUI 3">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Akinome/genshin-music-studio" alt="License"></a>
</p>

## 核心亮点

- **AI 扒谱**：内置 Basic Pitch ONNX 模型，C# 原生推理，无需 Python、PyTorch 或 uv
- **视觉扒谱**：识别原琴演奏视频里的 14 / 21 键高亮与长按状态，直接还原按键和时长
- **应用内 B 站搜索**：带视频封面、UP 主、时长和播放量，可默认给关键词追加「原琴」
- **MIDI 编辑页**：拖动改音符、框选、新建、撤销重做、滚轮缩放、按住鼠标中键平移、全曲时长调整与带时间线试听
- **原神自动弹奏**：输出单音、限域、标准 Type 0 MIDI，可直接喂给常见自动弹奏 / 自动演奏工具
- **应用内播放与演奏**：瀑布流 / 21 键键盘可视化，内置 13 种原神乐器采样，支持在原神窗口内前台或后台弹奏
- **工具自检**：发布包内置 yt-dlp；缺少 yt-dlp 或 ffmpeg 时主动提示并可一键下载安装
- **多语言界面**：简体中文、English、日本語，切换即时生效并自动保存

## 界面截图

以下截图来自当前版本界面：

| 链接一键处理 | 本地文件 |
|---|---|
| ![链接一键处理](docs/images/main.png) | ![本地文件](docs/images/local.png) |

| 播放 | MIDI 编辑 |
|---|---|
| ![播放](docs/images/player.png) | ![MIDI 编辑](docs/images/editor.png) |

| 演奏 | 谱库与模型评估 |
|---|---|
| ![演奏](docs/images/performance.png) | ![谱库与模型评估](docs/images/library.png) |

| 设置与工具状态 | 应用内 B 站搜索 |
|---|---|
| ![设置](docs/images/environment.png) | ![应用内 B 站搜索](docs/images/bilibili-search.png) |

## 下载与快速开始

前往 [Releases](https://github.com/Akinome/genshin-music-studio/releases/latest) 下载最新发布包：

```text
GenshinMusicStudio-win-x64.zip
```

解压后双击根目录的 `GenshinMusicStudio.WinUI.exe` 运行：

```text
GenshinMusicStudio-win-x64/
├── GenshinMusicStudio.WinUI.exe  启动入口
├── README.txt                    使用说明
├── LICENSE                       许可证
├── THIRD_PARTY_NOTICES.md        第三方说明
└── app/                          程序、依赖、语言资源、乐器采样、内置模型和内置 yt-dlp
```

请完整解压使用，不要单独移动启动入口或删除 `app` 文件夹。

### 从源码构建

环境要求：

- Windows 10 1809 或更高版本
- .NET 8 SDK

构建可运行发布目录：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后直接运行：

```text
release\GenshinMusicStudio-win-x64\GenshinMusicStudio.WinUI.exe
```

也可以双击源码根目录的 `启动软件.cmd`；如果还没有发布目录，它会自动构建后再启动。构建脚本还会生成 `release\GenshinMusicStudio-win-x64.zip`，这就是发布包。

只打包不跑测试：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SkipTests
```

构建并启动：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Run
```

生成发布包：

```powershell
powershell -ExecutionPolicy Bypass -File packaging\package_release.ps1
```

## 原神自动弹奏 / 自动演奏

本工具不是自动弹奏器本身，而是负责把歌曲**变成自动弹奏器能直接使用的琴谱 MIDI**。想在游戏里自动弹奏，按下面三步走：

1. 在「链接一键处理」页粘贴 Bilibili / YouTube 链接，或选择本地音频、视频、MIDI
2. 运行 AI 扒谱或视觉扒谱，并转换得到 `genshin` 目录下的 `歌名_genshin.mid`
3. 把这个 MIDI 导入你惯用的**原神自动弹奏 / 自动演奏**工具即可

输出的 MIDI 已按自动弹奏工具的常见要求处理好：

- **单音**：游戏内一次只能弹一个音，和弦会自动拆成琶音或只保留主旋律
- **琴音域**：所有音符折叠到风物之诗琴音域（默认 C3–B5，可配置）
- **按键间隔**：可设定最短间隔并自动放慢，避免音符过密按不过来
- **标准 MIDI**：单轨 Type 0，兼容绝大多数自动弹奏工具
- **黑键处理**：`raw` / `optimized` 保留原始音高，最终 `genshin` MIDI 在「自动移调减少黑键」开启时自动选择黑键最少的移调量，再把少量剩余黑键就近映射到白键

不需要自动弹奏工具时，应用内也自带播放页，可以直接试听转换结果。

## AI 扒谱（Basic Pitch ONNX）

AI 扒谱只保留并内置 **Basic Pitch ONNX**（Spotify 开源复音模型）：

- 直接通过 C# + ONNX Runtime 推理，不需要 Python、PyTorch、TensorFlow 或 uv
- 采用批量窗口推理（Batch=4），并降低了默认最短音符长度限制，减少长音 / 短音被截断的情况
- 能识别全部 88 键（含黑键）
- Piano Transcription、Demucs、CREPE、librosa pyin 以及 Python 后端已全部移除

使用方式：

- 「链接一键处理」页：粘贴链接后点「AI扒谱选中视频」或走完整流水线
- 「本地文件」页：选择音频 / 视频后点「提取音频 + AI扒谱 + 转换」「仅 AI 扒谱」或「仅 MIDI 转换」

> AI 扒谱结果取决于音频质量、混音复杂度、模型和参数，不承诺所有歌曲都能 100% 还原；有完整原琴键盘画面的视频，优先使用视觉扒谱。

## 视觉扒谱（视频按键识别）

除了听声音的 AI 扒谱，还可以**看画面**扒谱：原琴演奏视频里每次按键都会闪白，软件逐帧检测琴键的高亮与颜色持续状态，直接还原「谁在什么时候按了哪个键」，不经过音高识别，理论上更接近演奏者实际输入。

- 支持标准的 7×3 三排 21 键键盘，也支持省略中音排、仅显示高音与低音谱号的 7×2 两排 14 键键盘
- 键位自动测量：先从画面里定位 7×2 / 7×3 琴键网格，定位失败才回退到 1080p 三排模板
- 自动提取音频做时间校准：扫描候选时移，选音高确认率最高的偏移（很多演奏视频画面比声音提前约 0.2 秒）
- 长按识别：起音闪光消失后继续跟踪键体颜色，直到按键真正释放，因此圆号等需要长按的乐器也能保留持续时长
- 输出 `歌名_visual.mid`，音符全部落在 21 键音域内，可直接进谱库、播放页或自动弹奏工具

使用方式：

- 「链接一键处理」页：点「视觉扒谱（按键识别）」，或在 B 站搜索结果里点「视觉扒谱选中视频」
- 「本地文件」页：选择演奏视频（mp4 / mkv / webm），点「视觉扒谱（视频按键）」

适用条件与限制：

- 最适合**全屏录制的两排或三排原琴演奏画面**（1080p 最佳，其他 16:9 分辨率按比例缩放定位）
- 画面被裁剪、加黑边或键盘被 UI 遮挡导致定位失败时，会回退到标准 1080p 三排模板，两排视频在回退后可能识别不到按键
- 30fps 视频下极快连打（间隔小于 33ms）可能漏检
- 原生 C# + OpenCV 实现，不需要 Python 环境；分析耗时取决于视频分辨率、帧率和时长

## 应用内 B 站搜索

不用离开软件，在「链接一键处理」页的搜索框输入关键词就能搜索 B 站视频，结果列表带封面、UP 主、时长和播放量：

- 勾选「关键词默认加「原琴」」后，搜索会自动拼成 `关键词 原琴`，开关状态会被记住
- 也可以直接粘贴 BV 号或完整链接，会跳过搜索直接填入链接
- 选中结果后可「填入链接」，或直接点「AI扒谱选中视频」「视觉扒谱选中视频」走对应流水线
- 搜索结果按「UP主 - 标题」命名输出，和常见原琴曲库的组织方式一致
- 搜索为原生 C# 实现（含 WBI 签名），只依赖网络，不需要 Python；遇到风控可在下载页复用已有的 cookies.txt

## MIDI 编辑页

编辑页与播放页相互独立，用来精细修改 MIDI 后再保存：

- **保留未保存内容**：切换到其他页面再回来不会丢失当前编辑；确认无误后按 `Ctrl + S` 或点「另存为」保存
- **编辑音符**：左键拖动音符可同时修改开始时间和音高；拖动音符右端修改时长；`Ctrl + 点击` 多选后拖动可整组移动；空白处拖动框选，靠近谱面边缘会自动滚动；点「新建音符」或按 `N` 后点击空白处连续添加
- **视图操作**：滚轮上下滚动；`Shift + 滚轮`（或触控板横向滑动）左右滚动；`Ctrl + 滚轮` 以鼠标位置为中心放大 / 缩小；按住**鼠标中键拖动**可上下左右平移谱面，不影响音符、选区和播放头
- **展开谱面**：点「展开谱面」或按 `F11` 收起说明、文件路径、侧栏和底部日志，只保留参数栏；再次点击或按 `F11` 恢复
- **时间与时长**：顶部输入框可直接修改整首 MIDI 的时长，单位 `s` 显示在输入框旁，支持 `90`、`1:30`、`1m30s`、`90s` 等写法并自动换算为秒
- **试听**：点播放后红色播放线移动、谱面跟随滚动；可直接拖动红色播放线跳转位置；播放到末尾自动停止并回到起点
- **音色与键位**：编辑页可切换试听乐器；支持标准全键（88 键）、21 键、14 键高低音域、8 键鼓和 4 键鼓，谱面左侧显示对应游戏键位标识
- **快捷键**（完整列表见编辑页「操作说明与快捷键」）：

| 快捷键 | 作用 |
|---|---|
| `←` / `→` | 左右微调选中音符（`Ctrl` 加速） |
| `Shift + ←` / `→` | 调整选中音符时长 |
| `↑` / `↓` | 升降半音 |
| `Shift + ↑` / `↓` | 升降八度 |
| `Delete` | 删除选中音符 |
| `Ctrl + A` | 全选所有音符 |
| `Ctrl + Z` / `Ctrl + Y` | 撤销 / 重做（也支持 `Ctrl + Shift + Z`） |
| `N` | 切换「新建音符」模式 |
| `Esc` | 退出新建音符模式，或清空当前选择 |
| `Ctrl + O` / `Ctrl + S` | 打开 MIDI / 另存为 MIDI |
| `F11` | 展开 / 收缩谱面 |

## 应用内播放与演奏

### 播放页

- **瀑布流模式**：音符按原神琴音域折叠后从上往下落，底部判定线，正在演奏的音符高亮
- **21 键键盘模式**：原神风物之诗琴的 3×7 圆形键布局，音符接近时接近环缩向键位，到达时键位点亮并按下
- **21 键可播率**：按 BetterGenshinImpact 默认映射口径统计；先按八度折叠到 C3–B5，再判断是否精确命中 21 个琴键音高，显示为 `100.0%（1962 / 1962 个音符）` 这类格式
- **超出音域自动移调**：对所有播放生效，超出当前乐器音域的音符会按八度移到最近的按键上，谱面、本地发声和发往原神的按键都按移调后的音高播放
- **进度条拖动**：播放或暂停时可拖动进度条跳转位置
- **13 种原神乐器采样**：风物之诗琴、镜花之琴、镜花之琴(旧版)、老旧的诗琴、悠可琴、跃律琴、谐律键琴、余音、晚风圆号、沃雅妮莎、荒泷·盛世豪鼓、绮筵之鼓、聚聚鼓——每个键位对应原神游戏原音采样，多音自然混音
- **音量与音符力度**：实时可调，音频选择随应用记住

旋律乐器采样与发声配置来自 [genshin.music](https://github.com/Specy/genshin-music) 项目；荒泷·盛世豪鼓与绮筵之鼓同音，均为 A/S/K/L 四键布局；聚聚鼓为 8 键（A/S/K/L 低音 + Q/W/I/O 高音）；鼓声已按 [Genshin Impact Instrument SoundFonts](https://github.com/StarryCosmosPiano/Genshin-Impact-Instrument-Soundfont) 收录的原神游戏音频校正（游戏音频版权归米哈游所有）。

### 演奏页

- 点击屏幕上的琴键或直接使用电脑键盘弹奏
- 21 键：`QWERTYU` / `ASDFGHJ` / `ZXCVBNM` 三排
- 14 键乐器：高音排 `QWERTYU`、低音排 `ASDFGHJ`
- 鼓乐器：荒泷·盛世豪鼓 / 绮筵之鼓为 `A S K L`，聚聚鼓为 `A S K L` + `Q W I O`
- 可随时切换乐器和音量

### 在原神里自动弹奏

播放页打开「原神内弹奏」后，按键会直接送进游戏窗口（后台模式走投递消息，切到别的窗口也能继续），需要以管理员身份运行本程序。若弹奏途中被对话、菜单、多人界面等打断而退出乐器界面，残留的按键会打到游戏里造成误操作，因此播放页提供「演奏守卫」：

- **自动取样**：播放开始时自动记录右上角「退出」按钮上的 5 个像素作为基准（琴键和背景会随演奏变化，只有这个按钮能判断界面在不在）。请先打开乐器界面再播放
- **自动暂停**：演奏中每 30ms 重新比对这 5 个像素，按钮消失（被 Esc、对话、多人界面等打断退出乐器界面）就暂停播放并松开全部按键，界面恢复后再手动继续
- **自检**：取样时会同时读按钮外侧的背景做对照，取到的和背景太接近就重试，并在状态栏说明原因；重试多次仍失败则本次不启用守卫
- **切换**：切换分辨率、窗口模式或乐器后不用手动重取样，下次播放会自动重新取
- **实现要点**：只读原神窗口自身的设备上下文，不取屏幕 DC（取屏幕 DC 会和 DWM 抢锁，alt+tab 切窗口时整个系统会卡）；窗口被完全遮住或最小化时读到的是空白画面，这种情况按“未知”处理，不当成界面已关闭，所以切窗口不会误暂停

## 谱库与模型评估

- 管理谱库目录：添加、删除、设为默认谱库，并把 MIDI 迁移到新位置
- 在谱库页面直接播放整个目录或选中 MIDI，与播放页共用同一套播放与可视化逻辑
- 模型评估：选择人工参考 MIDI 和模型生成 MIDI，计算 Note F1、Onset、Pitch 和时长比例，用于比较不同模型或人工谱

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

「仅 AI 扒谱」模式只输出原始 MIDI，不做原神简化。

## 外部工具：yt-dlp 与 ffmpeg

- **yt-dlp**：发布包已内置在 `app\tools\yt-dlp.exe`，开箱即用
- **ffmpeg**：体积较大，未内置；用于音频 / 视频解码和格式转换，系统 PATH 中已有 ffmpeg 时会直接使用
- **自动检测与提示**：
  - 「链接一键处理」页缺少 `yt-dlp` 或 `ffmpeg` 时，页面顶部会显示黄色提示条，点击下载、AI 扒谱或视觉扒谱前还会弹窗列出缺少的工具并询问是否「立即安装」
  - 「本地文件」页缺少 `ffmpeg` 时会显示提示条，处理音频 / 视频前会先弹窗确认再下载安装（纯 MIDI 转换不受影响）
  - 「设置」页可查看 `yt-dlp` / `ffmpeg` 的安装状态、版本号和路径，并可手动点击「安装/更新 yt-dlp」「安装/更新 ffmpeg」
- **安装位置与优先级**：自动安装到 `%LOCALAPPDATA%\GenshinMusicStudio\tools`（无需管理员权限）；查找顺序为 用户工具目录 → 程序目录 `tools` → 程序目录 → 系统 PATH

## 多语言与设置

- 在「设置」→「语言」可切换简体中文、English、日本語，切换后即时生效并自动保存，不影响当前已打开或正在编辑的文件
- 设置页同时显示语言、外部工具依赖状态、内置 Basic Pitch ONNX 模型和 ONNX Runtime 状态
- 编辑页、播放页、提示和帮助说明均已同步三语

## 自动构建与发布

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

也可以在 GitHub 仓库的 **Actions → Build and Release → Run workflow** 中手动运行，填写版本号和 Release 说明（版本号可写 `v0.5.5` 或 `0.5.5`，缺少前导 `v` 会自动补全）。若标签不存在，工作流会在当前提交创建并推送标签。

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

纯业务逻辑集中在 `GenshinMusicStudio.Core`，包括 MIDI 解析、21 键与乐器布局、主旋律提取、MIDI 写出、B 站 WBI 签名、时长文本解析和设置序列化。WinUI、音频设备和 Win32 消息发送属于平台集成层，不计入单元测试覆盖率。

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
├── GenshinMusicStudio.Core/    可测试的 MIDI、布局、编曲、本地化与设置逻辑
├── GenshinMusicStudio.Core.Tests/  xUnit 单元测试与覆盖场景
├── tools/                      MIDI 诊断、视觉扒谱原型与图标生成工具
├── scripts/                    开发辅助脚本
├── samples/                    示例 MIDI
├── packaging/                  Release 打包脚本与启动器
├── docs/images/                README 截图
└── release/                    构建生成的 exe、依赖和 zip（不提交到 Git）
```

## 已知限制

- Basic Pitch 当前使用 CPU 推理，无 NVIDIA GPU 加速路径
- 复杂混音、混响重的录音和现场版本更容易识别错误
- 视觉扒谱需要完整可见的 14 / 21 键键盘画面，裁剪、遮挡或极快连打会影响识别
- 发布包已内置 yt-dlp；ffmpeg 体积较大未内置，可在软件内一键下载安装（也可使用系统已安装的 ffmpeg）

## 关键词

原神自动弹奏 · 原神自动演奏 · 原神自动弹琴 · 原神琴谱 · 原神弹琴脚本 · 风物之诗琴 · 诗琴 · 晚风圆号 · 原神 MIDI 转换 · 音频转琴谱 · AI 扒谱 · 视觉扒谱 · B 站视频转 MIDI · MIDI 转原神 · MIDI 编辑器 · Genshin Impact lyre · genshin autoplay

## 许可证与致谢

本项目使用 GPL-3.0 许可证。

- Basic Pitch：Spotify，Apache-2.0
- BetterGI：UI 结构与视觉风格参考，GPL-3.0
- genshin.music：乐器采样与发声配置，MIT
- NAudio：音频播放，MIT
- yt-dlp：Unlicense
- FFmpeg：可选运行时下载，LGPL / GPL

更多信息见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
