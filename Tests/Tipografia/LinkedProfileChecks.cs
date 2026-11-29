using System.Text.Json;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

internal static class LinkedProfileChecks
{
    public static async Task RunAsync()
    {
        var temporario = Directory.CreateTempSubdirectory();
        try
        {
            var origem = Path.Combine(temporario.FullName, "origem");
            var pastaPerfis = Directory.CreateDirectory(Path.Combine(origem, "perfis")).FullName;
            var perfilBase = Path.Combine(pastaPerfis, "base.json");
            var camada = Path.Combine(pastaPerfis, "camada.json");
            var arquivo = Path.Combine(origem, "visual" + RepositorioComposicaoTipografiaJson.Extensao);
            var perfis = new RepositorioPerfilTipografiaJson();
            var composicoes = new RepositorioComposicaoTipografiaJson();
            await perfis.SalvarAsync(PerfilTipografia.CriarVazio("Base")
                .AdicionarOuAtualizarCategoria(new("texto", "Texto", estiloPadrao: new(tamanhoFonte: 14, corHex: "#112233"))), perfilBase);
            await perfis.SalvarAsync(CriarCamada("#223344"), camada);
            await composicoes.SalvarAsync(arquivo, [perfilBase, camada]);

            var publicado = await File.ReadAllTextAsync(arquivo);
            using var json = JsonDocument.Parse(publicado);
            Verificar(json.RootElement.GetProperty("Camadas").EnumerateArray().All(item => !Path.IsPathRooted(item.GetString())),
                "Os perfis devem ser referenciados relativamente à pasta da composição.");
            var referencias = await composicoes.CarregarAsync(arquivo);
            var original = await composicoes.ResolverAsync(referencias);
            Verificar(referencias.SequenceEqual([perfilBase, camada])
                && original.ObterEstiloEfetivo("texto") is { TamanhoFonte: 14, CorHex: "#223344" },
                "Carregar a composição deve respeitar a precedência e a herança visual.");

            var mudou = Path.Combine(temporario.FullName, "movido");
            Directory.Move(origem, mudou);
            arquivo = Path.Combine(mudou, Path.GetFileName(arquivo));
            referencias = await composicoes.CarregarAsync(arquivo);
            await perfis.SalvarAsync(CriarCamada("#AABBCC"), referencias[1]);
            var atualizado = await composicoes.ResolverAsync(referencias);
            Verificar(atualizado.ObterEstiloEfetivo("texto")?.CorHex == "#AABBCC"
                && original.ObterEstiloEfetivo("texto")?.CorHex == "#223344",
                "Reabrir deve ler a nova versão do arquivo de origem e manter o perfil resolvido independente.");

            await Rejeitar<JsonException>(() => perfis.CarregarAsync(arquivo));
            await Rejeitar<IOException>(() => composicoes.ResolverAsync([arquivo]));
            await Rejeitar<JsonException>(() => composicoes.SalvarAsync(arquivo, [arquivo]));
            await Rejeitar<JsonException>(() => composicoes.SalvarAsync(arquivo, [referencias[0], referencias[0]]));
            await Rejeitar<JsonException>(() => composicoes.ResolverAsync(["https://example.invalid/perfil.json"]));
            await Rejeitar<JsonException>(() => composicoes.ResolverAsync([@"\\servidor\perfis\base.json"]));
            using (var cancelado = new CancellationTokenSource())
            {
                cancelado.Cancel();
                await Rejeitar<OperationCanceledException>(() => composicoes.SalvarAsync(arquivo, referencias, cancelado.Token));
            }

            File.Delete(referencias[1]);
            var relido = await composicoes.CarregarAsync(arquivo);
            Verificar(relido.SequenceEqual(referencias), "Uma camada removida externamente deve continuar disponível na lista para correção.");
            await Rejeitar<FileNotFoundException>(() => composicoes.ResolverAsync(relido));
            await Rejeitar<FileNotFoundException>(() => composicoes.SalvarAsync(arquivo, relido));
            Verificar(await File.ReadAllTextAsync(arquivo) == publicado,
                "Falhas de referência e gravações canceladas devem preservar a composição salva.");

            var invalido = Path.Combine(mudou, "invalido" + RepositorioComposicaoTipografiaJson.Extensao);
            await File.WriteAllTextAsync(invalido, """
                {"Formato":"MaestriniDev.Tipografia.Composicao","Versao":99,"Camadas":["perfis/base.json"]}
                """);
            await Rejeitar<JsonException>(() => composicoes.CarregarAsync(invalido));
        }
        finally { temporario.Delete(recursive: true); }
    }

    private static PerfilTipografia CriarCamada(string cor) => PerfilTipografia.CriarVazio("Camada")
        .AdicionarOuAtualizarCategoria(new("texto", "Texto", estiloPadrao: new(corHex: cor)));

    private static async Task Rejeitar<T>(Func<Task> executar) where T : Exception
    {
        try { await executar(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Esperava a rejeição {typeof(T).Name}.");
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
