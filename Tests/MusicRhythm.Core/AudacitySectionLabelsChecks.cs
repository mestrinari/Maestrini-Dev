using System.Globalization;
using System.Text;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class AudacitySectionLabelsChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var audio = Path.Combine(root, "sections.wav");
        var destination = Path.Combine(root, "sections.TXT");
        await File.WriteAllTextAsync(audio, "original");
        StructuralSection[] sections = [new(0, 5.25, "A"), new(5.25, 9.125), new(9.125, 12, "A")];
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            await AudacitySectionLabels.ExportAsync(destination, audio, sections, default);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        const string expected = "0.000000000\t5.250000000\tSeção 1 · grupo A\n"
            + "5.250000000\t9.125000000\tSeção 2\n"
            + "9.125000000\t12.000000000\tSeção 3 · grupo A\n";
        check((await File.ReadAllBytesAsync(destination)).SequenceEqual(Encoding.UTF8.GetBytes(expected)),
            "Audacity region labels use UTF-8 without BOM, tabs and decimal points even under pt-BR");

        await RejectAsync<OperationCanceledException>(() =>
            AudacitySectionLabels.ExportAsync(destination, audio, sections, new CancellationToken(true)));
        await RejectAsync<InvalidOperationException>(() =>
            AudacitySectionLabels.ExportAsync(destination, audio, [], default));
        check(await File.ReadAllTextAsync(destination) == expected && !Directory.EnumerateFiles(root, ".music-export-*").Any(),
            "Canceled and empty label exports preserve existing markers");

        await RejectAsync<IOException>(() => AudacitySectionLabels.ExportAsync(audio, audio, sections, default));
        check(await File.ReadAllTextAsync(audio) == "original", "Exporting labels cannot replace the selected WAV");
    }

    private static async Task RejectAsync<TException>(Func<Task> export) where TException : Exception
    {
        try { await export(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name} while exporting markers.");
    }
}
