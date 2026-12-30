using System.Globalization;

namespace GenshinMusicStudio.Core;

public static class MidiModelEvaluator
{
    public static Dictionary<string, string> Evaluate(string referencePath, string predictionPath, double tolerance = 0.05)
    {
        var (reference, refDuration) = MidiSequenceReader.Read(referencePath);
        var (predicted, predDuration) = MidiSequenceReader.Read(predictionPath);

        var used = new bool[reference.Count];
        var onsetMatches = 0;
        var pitchMatches = 0;
        var onsetErrorSum = 0.0;

        foreach (var pred in predicted)
        {
            var bestIndex = -1;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < reference.Count; i++)
            {
                if (used[i]) continue;
                var distance = Math.Abs(pred.Start - reference[i].Start);
                if (distance <= tolerance && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0) continue;
            used[bestIndex] = true;
            onsetMatches++;
            onsetErrorSum += bestDistance;
            if (pred.Pitch == reference[bestIndex].Pitch) pitchMatches++;
        }

        double precision = predicted.Count == 0 ? 0 : (double)pitchMatches / predicted.Count;
        double recall = reference.Count == 0 ? 0 : (double)pitchMatches / reference.Count;
        double f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);

        static string Pct(double value) => (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        return new Dictionary<string, string>
        {
            ["参考音符"] = reference.Count.ToString(CultureInfo.InvariantCulture),
            ["识别音符"] = predicted.Count.ToString(CultureInfo.InvariantCulture),
            ["命中音符"] = pitchMatches.ToString(CultureInfo.InvariantCulture),
            ["精确率 Precision"] = Pct(precision),
            ["召回率 Recall"] = Pct(recall),
            ["Note F1"] = f1.ToString("0.000", CultureInfo.InvariantCulture),
            ["Onset 命中率"] = Pct(reference.Count == 0 ? 0 : (double)onsetMatches / reference.Count),
            ["Pitch 准确率"] = Pct(onsetMatches == 0 ? 0 : (double)pitchMatches / onsetMatches),
            ["平均起音误差"] = (onsetMatches == 0 ? 0 : onsetErrorSum / onsetMatches * 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ms",
            ["时长比例"] = refDuration <= 0 ? "-" : (predDuration / refDuration).ToString("0.000", CultureInfo.InvariantCulture),
        };
    }
}
