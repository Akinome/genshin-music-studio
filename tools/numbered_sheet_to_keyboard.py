#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Convert a numbered Genshin sheet (high ①-⑦ / mid 1-7 / low 一-七) to 21-key keyboard sheet text.

Tokens are spread over 4-beat bars with at most 3 tokens per beat, matching the
format consumed by tools/keyboard_sheet_to_midi.py. Parenthesised tokens become
chords; legend and section lines are skipped.
"""
import argparse
import math
import os
import sys

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

HIGH_NOTES = "①②③④⑤⑥⑦"
MIDDLE_NOTES = "1234567"
LOW_NOTES = "一二三四五六七"
HIGH_KEYS = "QWERTYU"
MIDDLE_KEYS = "ASDFGHJ"
LOW_KEYS = "ZXCVBNM"

SKIP_PREFIXES = ("高音", "中音", "低音", "主旋律", "伴奏", "电脑谱", "《", "BPM", "#")


def key_for(char):
    if char in HIGH_NOTES:
        return HIGH_KEYS[HIGH_NOTES.index(char)]
    if char in MIDDLE_NOTES:
        return MIDDLE_KEYS[MIDDLE_NOTES.index(char)]
    if char in LOW_NOTES:
        return LOW_KEYS[LOW_NOTES.index(char)]
    return None


def parse_tokens(line):
    tokens = []
    index = 0
    while index < len(line):
        char = line[index]
        if char in "（(":
            close = "）" if char == "（" else ")"
            end = line.find(close, index)
            if end < 0:
                end = len(line)
            keys = [key_for(c) for c in line[index + 1:end]]
            keys = [key for key in keys if key]
            if keys:
                tokens.append("(" + "".join(keys) + ")")
            index = end + 1
        else:
            key = key_for(char)
            if key:
                tokens.append(key)
            index += 1
    return tokens


def split_bars(tokens):
    bars = []
    rest = list(tokens)
    while rest:
        chunk, rest = rest[:12], rest[12:]
        beats = 4 if len(chunk) >= 7 else max(1, math.ceil(len(chunk) / 3))
        base, extra = divmod(len(chunk), beats)
        groups, position = [], 0
        for beat in range(beats):
            size = base + (1 if beat < extra else 0)
            groups.append(" ".join(chunk[position:position + size]))
            position += size
        bars.append(" / ".join(group for group in groups if group))
    return bars


def convert(text):
    bars = []
    for raw in text.splitlines():
        line = raw.strip()
        if not line or any(line.startswith(prefix) for prefix in SKIP_PREFIXES):
            continue
        tokens = parse_tokens(line)
        if tokens:
            bars.extend(split_bars(tokens))
    return bars


def main():
    parser = argparse.ArgumentParser(description="数字简谱转 21 键电脑谱文本")
    parser.add_argument("input", help="数字简谱文本文件")
    parser.add_argument("-o", "--output", required=True, help="输出电脑谱文本路径")
    args = parser.parse_args()

    with open(args.input, "r", encoding="utf-8") as handle:
        text = handle.read()
    bars = convert(text)
    directory = os.path.dirname(args.output)
    if directory:
        os.makedirs(directory, exist_ok=True)
    with open(args.output, "w", encoding="utf-8") as handle:
        handle.write("\n".join(bars) + "\n")
    print("bars: %d -> %s" % (len(bars), args.output))


if __name__ == "__main__":
    main()
