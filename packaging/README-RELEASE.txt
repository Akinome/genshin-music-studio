Genshin Music Studio - Windows x64
==================================

启动方式：
双击根目录的 GenshinMusicStudio.WinUI.exe 运行。

目录结构：
- GenshinMusicStudio.WinUI.exe：启动入口
- README.txt：本说明
- LICENSE / THIRD_PARTY_NOTICES.md：许可证与第三方说明
- app\：程序、依赖、语言资源、乐器采样、内置 Basic Pitch 模型和内置 yt-dlp（app\tools\yt-dlp.exe）

请完整解压后使用，不要单独移动启动器，也不要删除 app 文件夹。

基础功能：
- WinUI 3 原生界面
- 内置 Basic Pitch ONNX 原生 AI 扒谱（C# 直接推理，无需 Python、PyTorch 或 uv）
- 视觉扒谱：识别原琴视频画面中的按键高亮还原 MIDI
- raw / optimized / genshin 三份 MIDI 输出
- 模型评估

下载工具：
- yt-dlp：已内置在 app\tools\yt-dlp.exe，开箱即用；「设置」页也可安装最新版到本机用户目录
- ffmpeg：未内置以控制包体积，用于音频格式转换。首次从链接下载时若缺少会自动弹窗提醒，
  点击「立即安装」或在「设置」页点「安装/更新 ffmpeg」即可自动下载安装（无需管理员权限）。
  若系统 PATH 中已有 ffmpeg，会直接使用系统的。

许可证：
GPL-3.0。第三方说明见仓库 THIRD_PARTY_NOTICES.md。
