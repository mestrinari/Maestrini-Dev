using System.Text.Json;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

internal static class PerfilJsonChecks
{
    public static async Task RunAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(directory.FullName, "perfil.json");
            var repository = new RepositorioPerfilTipografiaJson();
            Check(await repository.CarregarAsync(file) is null, "Arquivo ausente deve retornar nulo.");
            const string legacy = """
                {"Nome":"Legado","Categorias":[{"Id":"texto","NomeExibicao":"Texto"}],
                 "EstilosPersonalizados":{"texto":{"CorHex":"#123456","Italico":false}}}
                """;
            File.WriteAllText(file, legacy);
            var profile = await repository.CarregarAsync(file) ?? throw new InvalidOperationException("Perfil legado ausente.");
            Check(profile.Nome == "Legado" && profile.ObterEstiloEfetivo("texto")?.CorHex == "#123456",
                "O formato anterior deve preservar identidade e estilo.");
            Check(profile.ObterEstiloEfetivo("texto") is { CorFundoHex: null, Tachado: null },
                "Perfis antigos devem herdar as novas decorações.");
            profile.ObterCategoria("texto")!.DefinirEstiloPadrao(new(corFundoHex: "#88335577", tachado: true));
            profile.DefinirEstiloPersonalizado("texto", profile.EstilosPersonalizados.Single().Value with { Tachado = false });

            await repository.SalvarAsync(profile, file);
            var saved = File.ReadAllText(file);
            using var json = JsonDocument.Parse(saved);
            Check(json.RootElement.GetProperty("Versao").GetInt32() == 1
                && (await repository.CarregarAsync(file))?.ObterEstiloEfetivo("texto")
                    is { CorHex: "#123456", CorFundoHex: "#88335577", Tachado: false, Italico: false },
                "Salvar e carregar deve preservar o fundo da categoria e a desativação explícita na personalização.");

            var broken = Path.Combine(directory.FullName, "invalido.json");
            foreach (var fixture in new[]
            {
                "null",
                """{"Versao":99}""",
                """{"Categorias":[null]}""",
                """{"Categorias":[{"Id":"x","NomeExibicao":"X"},{"Id":" X ","NomeExibicao":"Y"}]}""",
                """{"EstilosPersonalizados":{"inexistente":{"CorHex":"#FFFFFF"}}}""",
                """{"MapeamentosRoslyn":{"99999":"categoria"}}""",
                """{"RegrasManuais":[{"Id":"regra","CategoriaId":"ausente","PadraoRegex":"olá"}]}""",
                """{"Nome":"a","Nome":"b"}"""
            })
            {
                File.WriteAllText(broken, fixture);
                try
                {
                    await repository.CarregarAsync(broken);
                    throw new InvalidOperationException("Perfil inválido foi aceito.");
                }
                catch (JsonException) { Check(File.ReadAllText(broken) == fixture, "A leitura deve preservar o arquivo inválido."); }
            }

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                await repository.SalvarAsync(profile, file, canceled.Token);
                throw new InvalidOperationException("Gravação cancelada foi publicada.");
            }
            catch (OperationCanceledException) { Check(File.ReadAllText(file) == saved, "Cancelamento deve preservar o perfil anterior."); }

            var blocked = Path.Combine(directory.FullName, "blocked.json");
            Directory.CreateDirectory(blocked);
            try
            {
                await repository.SalvarAsync(profile, blocked);
                throw new InvalidOperationException("Publicação para diretório deveria falhar.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Check(!Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(), "A falha de publicação deve remover o temporário.");
            }

            await Task.WhenAll(Enumerable.Range(0, 6)
                .Select(index => repository.SalvarAsync(PerfilTipografia.CriarVazio($"Perfil {index}"), file)));
            Check((await repository.CarregarAsync(file))?.Nome.StartsWith("Perfil ") == true
                && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                "Gravações simultâneas devem publicar um documento completo e limpar os temporários.");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
