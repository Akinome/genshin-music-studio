# Third-Party Notices

This project uses or references the following open-source projects and assets.

## Basic Pitch

- Project: Spotify Basic Pitch
- License: Apache License 2.0
- Usage: The ONNX model `GenshinMusicStudio.WinUI/Assets/Models/nmp.onnx` is redistributed for local transcription.
- Upstream: https://github.com/spotify/basic-pitch

## BetterGI

- Project: BetterGI / Better Genshin Impact
- License: GNU General Public License v3.0
- Usage: UI structure and visual style were used as a design reference. No BetterGI source files are redistributed in this repository.
- Upstream: https://github.com/babalae/better-genshin-impact

## genshin.music

- Project: genshin.music (Specy)
- License: MIT
- Usage: The melodic instrument samples and `meta.json` voicing configs under
  `GenshinMusicStudio.WinUI/Assets/Instruments/` come from this project, and its key layout,
  approach-ring playback visualization, and sustain/release audio behavior are used as a
  design reference.
- Upstream: https://github.com/Specy/genshin-music

## Genshin Impact Instrument SoundFonts

- Project: Genshin Impact Instrument SoundFonts (StarryCosmosPiano)
- Usage: The corrected drum samples for `DunDun` (荒泷·盛世豪鼓), `BanquetDrum`
  (绮筵之鼓, which shares the same 咔/咚 drum voice as 荒泷·盛世豪鼓), and
  `DjemDjemDrum` (聚聚鼓) under `GenshinMusicStudio.WinUI/Assets/Instruments/` were converted
  from the original game-audio SoundFonts. The original game audio belongs to
  HoYoverse / miHoYo.
- Upstream: https://github.com/StarryCosmosPiano/Genshin-Impact-Instrument-SoundFont

## NAudio

- Project: NAudio
- License: MIT
- Usage: Runtime dependency for polyphonic sample playback (instrument audio mixing).

## yt-dlp

- Project: yt-dlp
- License: Unlicense
- Usage: The standalone `yt-dlp.exe` is bundled under `app/tools/yt-dlp.exe` in release packages to download audio and video.
- Upstream: https://github.com/yt-dlp/yt-dlp

## FFmpeg (optional runtime download)

- Project: FFmpeg
- License: LGPL-2.1-or-later / GPL-2.0-or-later depending on the build configuration
- Usage: Not bundled in the release archive. When missing, users can choose to download a Windows build at runtime from https://www.gyan.dev/ffmpeg/builds/ (fallback: https://github.com/BtbN/FFmpeg-Builds). It is stored in the user's local application data directory.
- Upstream: https://ffmpeg.org
