using System.IO;
using MaestriniDev.Services.MusicTutor;

internal static class AudioUrlDownloadChecks
{
    public static void Run(Action<bool, string> assert)
    {
        assert(
            WslAudioDownloadService.ValidateUrl("  https://www.youtube.com/watch?v=dQw4w9WgXcQ  ")
            == "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            "ValidateUrl trims and accepts https URLs");

        assert(
            WslAudioDownloadService.ValidateUrl("http://example.com/song.mp3") == "http://example.com/song.mp3",
            "ValidateUrl accepts http URLs");

        foreach (var invalid in new[] { "", "   ", "file:///c:/song.wav", "javascript:alert(1)", "https://example.com/a b" })
        {
            var threw = false;
            try
            {
                WslAudioDownloadService.ValidateUrl(invalid);
            }
            catch (ArgumentException)
            {
                threw = true;
            }
            assert(threw, $"ValidateUrl rejects invalid input '{invalid}'");
        }

        var config = new MusicWslConfiguration(name => name switch
        {
            "MAESTRINI_DOWNLOAD_URL_SCRIPT_WSL" => "/tmp/download_url_audio.py",
            _ => null
        });

        var health = config.BuildDownloadUrlHealthStartInfo();
        assert(health.ArgumentList.Contains("--mode") && health.ArgumentList.Contains("health"),
            "BuildDownloadUrlHealthStartInfo configures health mode");

        var tempDir = Path.Combine(Path.GetTempPath(), "panda-url-download-check");
        var download = config.BuildDownloadUrlStartInfo("https://www.youtube.com/watch?v=abc", tempDir);
        assert(download.ArgumentList.Contains("download")
            && download.ArgumentList.Contains("--url")
            && download.ArgumentList.Contains("https://www.youtube.com/watch?v=abc")
            && download.ArgumentList.Contains("--output-dir"),
            "BuildDownloadUrlStartInfo passes download mode, URL and output-dir");
    }
}

