using Microsoft.UI.Xaml.Controls;

namespace GenshinMusicStudio_WinUI.Services;

public interface IMidiVisualization
{
    string Name { get; }
    void Initialize(
        Grid viewport,
        IReadOnlyList<MidiPlayer.MidiNote> notes,
        double duration,
        IReadOnlyList<bool>? playable = null,
        Func<int, bool>? pitchPlayable = null);
    void Update(double position);
    void Reset();
    void RenderIdle() { }
    void UpdateKeyAnimation(double position) { }
    void Resize() { }
}
