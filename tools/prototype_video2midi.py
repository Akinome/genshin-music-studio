"""Prototype: transcribe a Genshin lyre performance video to MIDI by watching key highlights.

Usage:
    python tools/prototype_video2midi.py analyze VIDEO [--start S] [--end E]
    python tools/prototype_video2midi.py transcribe VIDEO --out OUT.mid [--start S] [--end E]
"""
import argparse
import json
import sys
from pathlib import Path

import cv2
import numpy as np

KEY_X = [458, 625, 792, 959, 1127, 1294, 1461]
KEY_Y = [670, 800, 930]
PATCH_HALF = 20
PHYSICAL_ROWS = ["QWERTYU", "ASDFGHJ", "ZXCVBNM"]
DEGREE_SEMITONES = [0, 2, 4, 5, 7, 9, 11]
LOW_PITCH = 48


def key_center(index):
    row, col = divmod(index, 7)
    return KEY_X[col], KEY_Y[row]


def key_pitch(index):
    row, col = divmod(index, 7)
    octave = 2 - row
    return LOW_PITCH + octave * 12 + DEGREE_SEMITONES[col]


def key_label(index):
    row, col = divmod(index, 7)
    return PHYSICAL_ROWS[row][col]


def read_patches(cap, start_s, end_s):
    fps = cap.get(cv2.CAP_PROP_FPS)
    start_frame = int(round(start_s * cap.get(cv2.CAP_PROP_FPS)))
    cap.set(cv2.CAP_PROP_POS_FRAMES, start_frame)
    times, data = [], []
    frame_no = start_frame
    while True:
        pos_s = frame_no / fps
        if end_s is not None and pos_s > end_s:
            break
        ok, frame = cap.read()
        if not ok:
            break
        frame_no += 1
        patches = []
        for row, yc in enumerate(KEY_Y):
            for xc in KEY_X:
                patch = frame[yc - PATCH_HALF:yc + PATCH_HALF, xc - PATCH_HALF:xc + PATCH_HALF]
                patches.append(patch.astype(np.float32))
        times.append(pos_s)
        data.append(patches)
    return fps, np.asarray(times), np.asarray(data)


def analyze(video, start_s, end_s):
    cap = cv2.VideoCapture(str(video))
    fps, times, patches = read_patches(cap, start_s, end_s)
    cap.release()
    print(f"frames={len(times)} fps={fps:.3f} span={times[0]:.2f}..{times[-1]:.2f}")
    for idx in range(21):
        series = patches[:, idx]
        means = series.mean(axis=(1, 2, 3))
        lum = series.mean(axis=3)
        stds = lum.std(axis=(1, 2))
        base_mean = np.median(means)
        base_std = np.median(stds)
        peak = means.max()
        peak_t = times[int(means.argmax())]
        std_min = stds.min()
        print(f"{key_label(idx)} pitch={key_pitch(idx):2d} "
              f"mean_base={base_mean:6.1f} mean_max={peak:6.1f}@{peak_t:7.2f} "
              f"std_base={base_std:5.1f} std_min={std_min:5.1f}")


def detect_presses(times, patches):
    lum = patches.mean(axis=4)
    means = lum.mean(axis=(2, 3))
    stds = lum.std(axis=(2, 3))
    yy, xx = np.ogrid[-PATCH_HALF:PATCH_HALF, -PATCH_HALF:PATCH_HALF]
    hold_mask = xx * xx + yy * yy <= round(PATCH_HALF * 1.55) ** 2
    hold = np.median(patches[:, :, :, :, 0][:, :, hold_mask], axis=2)
    frame_duration = float(np.median(np.diff(times))) if len(times) > 1 else 1.0 / 30.0
    events = []
    for idx in range(21):
        mean_series = means[:, idx]
        std_series = stds[:, idx]
        hold_series = hold[:, idx]
        mean_base = np.median(mean_series)
        std_base = np.median(std_series)
        hold_base = np.median(hold_series)
        visible = mean_series > 0.7 * mean_base
        signal = np.where(visible, (std_base - std_series) / max(std_base, 1.0), 0.0)
        active = signal > 0.5
        idxs = np.where(active)[0]
        runs = []
        if len(idxs):
            start = idxs[0]
            prev = idxs[0]
            for i in idxs[1:]:
                if i - prev > 2:
                    runs.append((start, prev))
                    start = i
                prev = i
            runs.append((start, prev))
        for a, b in runs:
            release = b + 1
            while release < len(times) and visible[release] and hold_series[release] <= hold_base * 0.82:
                release += 1
            end = float(times[release]) if release < len(times) else float(times[b]) + frame_duration
            events.append({
                "key": key_label(idx),
                "pitch": key_pitch(idx),
                "start": float(times[a]),
                "end": end,
                "strength": float(signal[a:b + 1].max()),
            })
    events.sort(key=lambda ev: ev["start"])
    return events


def write_midi(path, events, total_seconds, ticks_per_beat=480, tempo=500000):
    import mido
    mid = mido.MidiFile(ticks_per_beat=ticks_per_beat)
    track = mido.MidiTrack()
    mid.tracks.append(track)
    track.append(mido.MetaMessage("set_tempo", tempo=tempo, time=0))
    tps = ticks_per_beat * 1_000_000 / tempo
    raw = []
    for ev in events:
        on = int(round(ev["start"] * tps))
        off = max(on + 1, int(round(ev["end"] * tps)))
        vel = int(np.clip(round(60 + ev["strength"] / 2), 40, 120))
        raw.append((on, 1, mido.Message("note_on", note=ev["pitch"], velocity=vel)))
        raw.append((off, 0, mido.Message("note_off", note=ev["pitch"], velocity=0)))
    raw.sort(key=lambda item: (item[0], item[1]))
    prev = 0
    for tick, _, msg in raw:
        track.append(msg.copy(time=tick - prev))
        prev = tick
    track.append(mido.MetaMessage("end_of_track", time=max(0, int(total_seconds * tps) - prev)))
    mid.save(str(path))


def transcribe(video, out, start_s, end_s, time_shift=0.0):
    cap = cv2.VideoCapture(str(video))
    fps, times, patches = read_patches(cap, start_s, end_s)
    cap.release()
    events = detect_presses(times, patches)
    duration = float(times[-1]) if len(times) else 0
    if time_shift:
        for ev in events:
            ev["start"] += time_shift
            ev["end"] += time_shift
    write_midi(out, events, duration)
    print(f"detected {len(events)} note events, duration {duration:.1f}s -> {out}")
    side = Path(out).with_suffix(".events.json")
    side.write_text(json.dumps(events, ensure_ascii=False, indent=1), encoding="utf-8")
    for ev in events[:40]:
        print(f"  {ev['start']:8.3f} {ev['key']} pitch={ev['pitch']} len={ev['end']-ev['start']:.3f}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["analyze", "transcribe"])
    parser.add_argument("video")
    parser.add_argument("--start", type=float, default=0)
    parser.add_argument("--end", type=float, default=None)
    parser.add_argument("--out", default="prototype_output.mid")
    parser.add_argument("--time-shift", type=float, default=0.0,
                        help="seconds to add to every event (audio/visual sync offset)")
    args = parser.parse_args()
    if args.mode == "analyze":
        analyze(args.video, args.start, args.end)
    else:
        transcribe(args.video, args.out, args.start, args.end, args.time_shift)


if __name__ == "__main__":
    main()
