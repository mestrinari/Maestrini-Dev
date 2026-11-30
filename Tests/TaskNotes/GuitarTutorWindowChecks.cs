using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Windows;

internal static class GuitarTutorWindowChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var window = new GuitarTutorWindow();
        try
        {
            var exportXml = (Button)window.FindName("ExportMusicXmlButton");
            var exportPdf = (Button)window.FindName("ExportPdfButton");
            var askTutor = (Button)window.FindName("AskTutorButton");
            var analyze = (Button)window.FindName("AnalyzeButton");
            var speak = (Button)window.FindName("SpeakFeedbackButton");
            var notes = (TextBox)window.FindName("TranscriptionNotesBox");
            var feedback = (TextBox)window.FindName("TutorFeedbackBox");

            window.SelectAudio("primeiro.wav");
            var result = new MusicAnalysisResult("1.0", 44100, 1, null, null, [],
                new TranscriptionResult("basic_pitch", 100, [new(0, 0.4, 60, "C4", 0.8)]));
            window.SetAnalysis(result, MusicSessionSummarizer.BuildPayload(result));
            check(notes.Text.Contains("C4") && exportXml.IsEnabled && exportPdf.IsEnabled && askTutor.IsEnabled,
                "The analyzed WAV shows notes and enables export and tutor feedback");
            feedback.Text = "Orientação do áudio anterior";

            window.SelectAudio("segundo.wav");
            check(analyze.IsEnabled && !exportXml.IsEnabled && !exportPdf.IsEnabled
                && !askTutor.IsEnabled && !speak.IsEnabled,
                "Selecting another WAV requires fresh analysis before export or feedback");
            check(notes.Text.Length == 0 && feedback.Text.Length == 0,
                "Selecting another WAV clears the previous transcription and feedback");
        }
        finally
        {
            window.Close();
        }
    }
}
