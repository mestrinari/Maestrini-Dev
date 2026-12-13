using MaestriniDev.Services.PetAi;
using NAudio.Wave;

internal static class FishLocalChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var name in new[] { "Panda - Acolhimento", "Panda", "Incompleto", "Nome.invalido" })
            {
                var path = root.CreateSubdirectory(name).FullName;
                File.WriteAllText(Path.Combine(path, "reference.wav"), "fixture");
                if (name != "Incompleto")
                    File.WriteAllText(Path.Combine(path, "reference.lab"), "Frase.");
            }

            var config = new PetWslConfiguration(key => key switch
            {
                "MAESTRINI_FISH_REFERENCES_WINDOWS" => root.FullName,
                "MAESTRINI_FISH_REFERENCES_WSL" => "/mnt/d/Referências Fish",
                "MAESTRINI_FISH_S2_GPU_PYTHON" => "/opt/fish-gpu/bin/python",
                _ => null
            });
            check(WslFishVoice.ListVoices(config).SequenceEqual(["Panda", "Panda - Acolhimento"]),
                "o catálogo Fish lista pares completos e mantém perfis separados");
            var start = config.Fish("print('teste')", "Panda - Acolhimento");
            check(start.FileName == "wsl.exe" && start.ArgumentList.Contains("--exec") &&
                start.ArgumentList[^2] == "/mnt/d/Referências Fish" && start.ArgumentList[^1] == "Panda - Acolhimento",
                "o Fish recebe caminho e voz como argumentos separados no WSL");
            var s2 = config.FishS2("print('teste')", "Panda");
            check(s2.ArgumentList.Any(arg => arg.EndsWith("/fish-speech-s2/bin/python", StringComparison.Ordinal)) &&
                s2.ArgumentList[^3] == "/mnt/d/Referências Fish" && s2.ArgumentList[^2] == "Panda" &&
                s2.ArgumentList[^1] == "s2",
                "o S2 usa ambiente separado e compartilha as referências locais");
            var s2Gpu = config.FishS2("print('teste')", "Panda", gpuCodec: true);
            check(s2Gpu.ArgumentList.Contains("/opt/fish-gpu/bin/python") && s2Gpu.ArgumentList[^1] == "--gpu-codec" &&
                !s2.ArgumentList.Contains("/opt/fish-gpu/bin/python"),
                "o codec GPU pode usar um ambiente próprio, mantendo o ambiente CPU");
            check(typeof(WslFishVoice).Assembly.GetManifestResourceInfo("Panda.FishSpeech.synthesize.py") is not null,
                "o worker Fish está embutido no executável");

            var source = Path.Combine(root.FullName, "original.wav");
            using (var writer = new WaveFileWriter(source, new WaveFormat(8000, 16, 1)))
                writer.Write(new byte[32000], 0, 32000);
            WslFishVoice.SaveReference("Panda Novo", source, " Olá, Panda. ", config);
            var saved = Path.Combine(root.FullName, "Panda Novo");
            check(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(Path.Combine(saved, "reference.wav"))) &&
                File.ReadAllText(Path.Combine(saved, "reference.lab")) == "Olá, Panda." &&
                WslFishVoice.ListVoices(config).Contains("Panda Novo"),
                "a referência Fish preserva o áudio original e publica o par de arquivos");
            var blockedOverwrite = false;
            try { WslFishVoice.SaveReference("Panda Novo", source, "Outra transcrição.", config); }
            catch (IOException) { blockedOverwrite = true; }
            check(blockedOverwrite && File.ReadAllText(Path.Combine(saved, "reference.lab")) == "Olá, Panda.",
                "o cadastro de referência protege vozes existentes");
            check(InferenceModelRegistry.Load().ForRuntime("faster-whisper").Select(model => model.Id)
                .SequenceEqual(["tiny", "base", "small", "medium"]),
                "o catálogo WSL disponibiliza os quatro modelos locais Whisper");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
