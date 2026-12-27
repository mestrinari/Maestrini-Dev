using System.Text.Json;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

internal static class DefaultCSharpProfileChecks
{
    public static async Task RunAsync()
    {
        var diretorio = Directory.CreateTempSubdirectory();
        try
        {
            var caminho = Path.Combine(diretorio.FullName, "padrao.json");
            var repo = new RepositorioPerfilTipografiaJson();
            var perfil = PerfilTipografia.CriarVazio("Escolhido").AdicionarOuAtualizarCategoria(
                new("texto", "Texto", estiloPadrao: new(corHex: "#115577")));
            Verificar(await repo.CarregarPadraoAsync(caminho, "CS") is null, "Sem padrão salvo, o editor deve iniciar com o comportamento anterior.");
            await repo.DefinirPadraoAsync(caminho, "CS", null);
            Verificar(!File.Exists(caminho), "Desativar um padrão ausente não precisa criar arquivo.");

            await repo.SalvarAsync(perfil, caminho);
            var exportado = File.ReadAllText(caminho);
            Verificar(await repo.CarregarPadraoAsync(caminho, "CS") is null && !exportado.Contains("PadraoCSharpAtivo"),
                "Salvar ou exportar um perfil normal não deve ativá-lo nas próximas janelas.");

            await File.WriteAllTextAsync(caminho, """{"Nome":"Padrão legado","PadraoCSharpAtivo":true}""");
            Verificar((await repo.CarregarPadraoAsync(caminho, "CS"))?.Nome == "Padrão legado"
                && await repo.CarregarPadraoAsync(caminho, "JSON") is null
                && Path.GetFileName(RepositorioPerfilTipografiaJson.CaminhoPadrao("CS")) == "TipografiaPadraoCSharp.json",
                "O padrão C# legado deve conservar seu arquivo e pertencer apenas ao C#.");

            await repo.DefinirPadraoAsync(caminho, "CS", perfil);
            perfil.ObterCategoria("texto")!.DefinirEstiloPadrao(new(corHex: "#998877"));
            var ativo = await new RepositorioPerfilTipografiaJson().CarregarPadraoAsync(caminho, "CS");
            Verificar(ativo?.Nome == "Escolhido" && ativo.ObterEstiloEfetivo("texto")?.CorHex == "#115577",
                "Uma nova instância deve recuperar a cópia que foi explicitamente ativada.");

            using (var cancelamento = new CancellationTokenSource())
            {
                cancelamento.Cancel();
                try
                {
                    await repo.DefinirPadraoAsync(caminho, "CS", null, cancelamento.Token);
                    throw new InvalidOperationException("Uma desativação cancelada foi gravada.");
                }
                catch (OperationCanceledException) { }
            }
            Verificar(await repo.CarregarPadraoAsync(caminho, "CS") is not null,
                "Uma desativação cancelada deve preservar o padrão ativo.");

            await repo.DefinirPadraoAsync(caminho, "CS", null);
            Verificar(await repo.CarregarPadraoAsync(caminho, "CS") is null
                && (await repo.CarregarAsync(caminho))?.ObterEstiloEfetivo("texto")?.CorHex == "#115577",
                "Desativar deve manter uma cópia importável do perfil anterior.");

            const string corrompido = "{";
            await File.WriteAllTextAsync(caminho, corrompido);
            try
            {
                await repo.DefinirPadraoAsync(caminho, "CS", null);
                throw new InvalidOperationException("Arquivo ilegível foi aceito.");
            }
            catch (JsonException) { }
            Verificar(await File.ReadAllTextAsync(caminho) == corrompido,
                "Uma falha na leitura deve preservar o arquivo existente.");

            await VerificarPadroesPorLinguagem(diretorio.FullName, repo);
        }
        finally { diretorio.Delete(recursive: true); }
    }

    private static async Task VerificarPadroesPorLinguagem(string diretorio, RepositorioPerfilTipografiaJson repo)
    {
        var json = Path.Combine(diretorio, Path.GetFileName(RepositorioPerfilTipografiaJson.CaminhoPadrao("JSON")));
        var css = Path.Combine(diretorio, Path.GetFileName(RepositorioPerfilTipografiaJson.CaminhoPadrao("CSS")));
        await repo.DefinirPadraoAsync(json, "JSON", PerfilTipografia.CriarVazio("Perfil JSON"));
        await repo.DefinirPadraoAsync(css, "CSS", PerfilTipografia.CriarVazio("Perfil CSS"));
        Verificar((await repo.CarregarPadraoAsync(json, "JSON"))?.Nome == "Perfil JSON"
            && (await repo.CarregarPadraoAsync(css, "CSS"))?.Nome == "Perfil CSS"
            && await repo.CarregarPadraoAsync(json, "CSS") is null,
            "Cada linguagem deve recuperar o padrão que lhe pertence.");

        await repo.DefinirPadraoAsync(json, "JSON", null);
        Verificar(await repo.CarregarPadraoAsync(json, "JSON") is null
            && (await repo.CarregarAsync(json))?.Nome == "Perfil JSON"
            && (await repo.CarregarPadraoAsync(css, "CSS"))?.Nome == "Perfil CSS",
            "Desativar o padrão JSON deve preservar o perfil importável e a ativação CSS.");
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
