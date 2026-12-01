namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal static class ScoreSystemLayout
{
    internal const int MaximumAutomaticMeasures = 8;

    internal static List<(int Start, int Count)> Build(int measures, IEnumerable<int> manualBreaks,
        int maximumMeasures, int? totalSystems)
    {
        if (measures == 0) return [];
        var boundaries = manualBreaks.Where(index => index > 0 && index < measures)
            .Append(0).Append(measures).Distinct().Order().ToArray();
        var sections = boundaries.Zip(boundaries.Skip(1), (start, end) => (Start: start, Length: end - start)).ToArray();
        var systems = new List<(int Start, int Count)>();
        if (totalSystems is null)
        {
            foreach (var (start, length) in sections)
                for (var offset = 0; offset < length; offset += maximumMeasures)
                    systems.Add((start + offset, Math.Min(maximumMeasures, length - offset)));
            return systems;
        }

        var counts = sections.Select(section => (section.Length - 1) / maximumMeasures + 1).ToArray();
        var desired = Math.Clamp(totalSystems.Value, counts.Sum(), measures);
        for (var current = counts.Sum(); current < desired; current++)
        {
            var next = Enumerable.Range(0, sections.Length)
                .Where(index => counts[index] < sections[index].Length)
                .MaxBy(index => sections[index].Length / (double)counts[index]);
            counts[next]++;
        }

        for (var index = 0; index < sections.Length; index++)
        {
            var (start, length) = sections[index];
            for (var row = 0; row < counts[index]; row++)
            {
                var count = length / counts[index] + (row < length % counts[index] ? 1 : 0);
                systems.Add((start, count));
                start += count;
            }
        }
        return systems;
    }
}
