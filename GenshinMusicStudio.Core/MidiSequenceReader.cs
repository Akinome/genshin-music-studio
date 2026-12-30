namespace GenshinMusicStudio.Core;

/// <summary>
/// Tempo-aware Standard MIDI File reader that returns note durations in seconds
/// and keeps percussion (MIDI channel 10 / index 9) out of melodic notes.
/// </summary>
public static class MidiSequenceReader
{
    public static (List<ParsedMidiNote> Notes, double Duration) Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Read(File.ReadAllBytes(path));
    }

    public static (List<ParsedMidiNote> Notes, double Duration) Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 14 || bytes[0] != 'M' || bytes[1] != 'T' || bytes[2] != 'h' || bytes[3] != 'd')
            throw new InvalidOperationException(Localization.LocalizationService.T("svc.invalidMidi"));

        var trackCount = ReadUInt16(bytes, 10);
        var division = ReadUInt16(bytes, 12);
        if ((division & 0x8000) != 0)
            throw new InvalidOperationException(Localization.LocalizationService.T("svc.smpteNotSupported"));
        var ticksPerBeat = division == 0 ? 480 : division;

        var tempoEvents = new List<(long Tick, int Tempo)> { (0, 500000) };
        var rawTracks = new List<List<(long Tick, byte Status, byte Data1, byte Data2)>>();
        var maxTick = 0L;

        var position = 14;
        for (var track = 0; track < trackCount && position + 8 <= bytes.Length; track++)
        {
            if (bytes[position] != 'M' || bytes[position + 1] != 'T' ||
                bytes[position + 2] != 'r' || bytes[position + 3] != 'k') break;
            var length = ReadUInt32(bytes, position + 4);
            var end = (int)Math.Min(bytes.Length, position + 8L + length);
            position += 8;

            var tick = 0L;
            var runningStatus = 0;
            var trackEvents = new List<(long Tick, byte Status, byte Data1, byte Data2)>();
            while (position < end)
            {
                tick += ReadVarLen(bytes, ref position, end);
                if (position >= end) break;

                var status = (int)bytes[position];
                if (status < 0x80)
                {
                    if (runningStatus == 0) break;
                    status = runningStatus;
                }
                else
                {
                    position++;
                    runningStatus = status < 0xF0 ? status : 0;
                }

                var kind = status & 0xF0;
                if (status == 0xFF)
                {
                    if (position >= end) break;
                    var metaType = bytes[position++];
                    var metaLength = ReadVarLen(bytes, ref position, end);
                    if (metaType == 0x51 && metaLength == 3 && position + 2 <= end)
                    {
                        var tempo = (bytes[position] << 16) | (bytes[position + 1] << 8) | bytes[position + 2];
                        if (tempo > 0) tempoEvents.Add((tick, tempo));
                    }
                    position = Math.Min(end, position + metaLength);
                }
                else if (status is 0xF0 or 0xF7)
                {
                    var sysexLength = ReadVarLen(bytes, ref position, end);
                    position = Math.Min(end, position + sysexLength);
                }
                else if (kind is 0x90 or 0x80)
                {
                    if (position + 1 >= end) break;
                    trackEvents.Add((tick, (byte)status, bytes[position], bytes[position + 1]));
                    position += 2;
                }
                else if (kind is 0xC0 or 0xD0)
                {
                    position += 1;
                }
                else
                {
                    if (position + 1 >= end) break;
                    position += 2;
                }
            }

            maxTick = Math.Max(maxTick, tick);
            position = end;
            rawTracks.Add(trackEvents);
        }

        tempoEvents.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        var tempoMap = new List<(long Tick, int Tempo)>();
        foreach (var item in tempoEvents)
        {
            if (tempoMap.Count > 0 && tempoMap[^1].Tick == item.Tick)
                tempoMap[^1] = item;
            else
                tempoMap.Add(item);
        }

        double TickToSeconds(long targetTick)
        {
            if (targetTick <= 0) return 0;
            double seconds = 0;
            long lastTick = 0;
            var tempo = 500000;
            foreach (var (changeTick, changeTempo) in tempoMap)
            {
                if (changeTick >= targetTick) break;
                seconds += (changeTick - lastTick) * tempo / (ticksPerBeat * 1_000_000.0);
                lastTick = changeTick;
                tempo = changeTempo;
            }
            seconds += (targetTick - lastTick) * tempo / (ticksPerBeat * 1_000_000.0);
            return seconds;
        }

        var notes = new List<ParsedMidiNote>();
        foreach (var track in rawTracks)
        {
            var active = new Dictionary<(int Channel, int Pitch), List<(long Tick, int Velocity)>>();
            foreach (var (tick, status, data1, data2) in track)
            {
                var kind = status & 0xF0;
                var channel = status & 0x0F;
                var key = (channel, (int)data1);
                if (kind == 0x90 && data2 > 0)
                {
                    if (channel == 9) continue;
                    if (!active.TryGetValue(key, out var list))
                        active[key] = list = new List<(long, int)>();
                    list.Add((tick, data2));
                }
                else if (kind == 0x80 || (kind == 0x90 && data2 == 0))
                {
                    if (!active.TryGetValue(key, out var list) || list.Count == 0) continue;
                    var (startTick, velocity) = list[0];
                    list.RemoveAt(0);
                    var start = TickToSeconds(startTick);
                    var endSec = TickToSeconds(tick);
                    if (endSec - start > 0.0005)
                        notes.Add(new ParsedMidiNote(start, endSec, data1, Math.Max(1, velocity)));
                }
            }

            foreach (var pair in active)
            {
                foreach (var (startTick, velocity) in pair.Value)
                {
                    var start = TickToSeconds(startTick);
                    notes.Add(new ParsedMidiNote(start, start + 0.05, pair.Key.Pitch, Math.Max(1, velocity)));
                }
            }
        }

        notes.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Pitch.CompareTo(b.Pitch));
        var lastNoteEnd = notes.Count > 0 ? notes.Max(note => note.End) : 0;
        return (notes, Math.Max(TickToSeconds(maxTick), lastNoteEnd));
    }

    private static int ReadUInt16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

    private static uint ReadUInt32(byte[] data, int offset)
        => ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

    private static int ReadVarLen(byte[] data, ref int position, int end)
    {
        var value = 0;
        for (var i = 0; i < 4 && position < end; i++)
        {
            var current = data[position++];
            value = (value << 7) | (current & 0x7F);
            if ((current & 0x80) == 0) break;
        }
        return value;
    }
}
