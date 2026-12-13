using System.Text.Json;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Services.PetAi.Knowledge;

internal static class PipelineConfigChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var directory = Directory.CreateTempSubdirectory("panda-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "pipeline.json");
            var config = PetAiPipelineConfigStore.Load(path);
            check(config.FormatRules.Count > 0 && !File.Exists(path),
                "configuração ausente fornece os padrões sem alterar o disco");

            const string invalid = "{ invalid JSON";
            File.WriteAllText(path, invalid);
            check(Rejected(() => PetAiPipelineConfigStore.Load(path)) && File.ReadAllText(path) == invalid,
                "configuração corrompida recebe diagnóstico e os bytes originais são preservados");
            check(Rejected(() => PetAiPipelineConfigStore.Save(config, path)) && File.ReadAllText(path) == invalid,
                "uma gravação baseada em versão obsoleta preserva a configuração existente");

            const string future = """{"SchemaVersion":42,"PrimaryModel":"future"}""";
            File.WriteAllText(path, future);
            check(Rejected(() => PetAiPipelineConfigStore.Load(path)) && File.ReadAllText(path) == future,
                "uma versão futura da configuração é reconhecida e preservada");
            const string outOfRange = """{"Proofreader":{"Temperature":9}}""";
            File.WriteAllText(path, outOfRange);
            check(Rejected(() => PetAiPipelineConfigStore.Load(path)) && File.ReadAllText(path) == outOfRange,
                "a configuração identifica os parâmetros inválidos");

            var key = OperatingSystem.IsWindows() ? "synthetic-fish-key-for-regression" : "";
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                PrimaryModel = "legacy",
                FormatRules = Array.Empty<object>(),
                InlineFormatRules = Array.Empty<object>(),
                FishAudio = new { ApiKey = key }
            }));
            var legacy = PetAiPipelineConfigStore.Load(path);
            check(legacy.PrimaryModel == "legacy" && legacy.FishAudio.ApiKey == key &&
                  legacy.FormatRules.Count == 0 && legacy.InlineFormatRules.Count == 0,
                "a configuração legada preserva a credencial e as listas vazias");
            var stale = PetAiPipelineConfigStore.Load(path);
            legacy.PrimaryModel = "migrated";
            PetAiPipelineConfigStore.Save(legacy, path);
            var saved = File.ReadAllText(path);
            var reloaded = PetAiPipelineConfigStore.Load(path);
            check(saved.Contains("SchemaVersion") && reloaded.FishAudio.ApiKey == key &&
                  (key.Length == 0 || !saved.Contains(key)) &&
                  reloaded.FormatRules.Count == 0 && reloaded.InlineFormatRules.Count == 0,
                "a migração protege a chave e mantém as listas vazias após salvar");
            check(Rejected(() => PetAiPipelineConfigStore.Save(stale, path)) && File.ReadAllText(path) == saved,
                "uma configuração obsoleta não substitui uma versão gravada por outra sessão");

            var emptyContext = PetKnowledgeStore.RetrieveAsync("consulta", [PetKnowledgeCollections.Glossary], true,
                default, Path.Combine(directory.FullName, "missing-index.json")).GetAwaiter().GetResult();
            check(emptyContext.Hits.Count == 0 && emptyContext.Warning is null,
                "uma base de conhecimento ainda vazia continua disponível");
            var brokenIndex = Path.Combine(directory.FullName, "broken-index.json");
            File.WriteAllText(brokenIndex, invalid);
            var degraded = PetKnowledgeStore.RetrieveAsync("consulta", [PetKnowledgeCollections.Glossary], true,
                default, brokenIndex).GetAwaiter().GetResult();
            check(degraded.Hits.Count == 0 && degraded.Warning is not null && File.ReadAllText(brokenIndex) == invalid,
                "a recuperação degradada sinaliza corrupção e preserva o índice");
            check(Rejected(() => PetKnowledgeStore.RetrieveAsync("consulta", [PetKnowledgeCollections.Glossary],
                false, default, brokenIndex).GetAwaiter().GetResult()), "a política estrita da recuperação propaga a falha");

            const string original = "Não altere item_id na linha 2, teste em C#.";
            check(TranscriptProofreaderService.AuditProtectedContent(original, "Não altere item_id na linha 2. Teste em C#!") is null &&
                  TranscriptProofreaderService.AuditProtectedContent("nao execute", "Não execute.") is null &&
                  TranscriptProofreaderService.AuditProtectedContent(original, "Altere item_id na linha 2. Teste em C#!") is not null &&
                  TranscriptProofreaderService.AuditProtectedContent(original, "Não altere item_id na linha 3, teste em C#.") is not null &&
                  TranscriptProofreaderService.AuditProtectedContent(original, "Não altere ref_id na linha 2, teste em C#.") is not null &&
                  TranscriptProofreaderService.AuditProtectedContent("ola pessoal em se charp e dot net", "Olá, pessoal, em C# e .NET.", ["se charp -> C#", ".NET"]) is null &&
                  TranscriptProofreaderService.AuditProtectedContent("ola pessoal", "Olá, pessoal em C#.", ["WPF"]) is not null,
                "a auditoria determinística detecta remoção de negações e alterações de números ou identificadores, respeitando o glossário");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static bool Rejected(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or InvalidDataException) { return true; }
        return false;
    }
}
