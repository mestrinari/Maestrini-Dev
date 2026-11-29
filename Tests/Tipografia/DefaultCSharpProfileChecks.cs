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
            Verificar(await repo.CarregarPadraoCSharpAsync(caminho) is null, "Sem padrão salvo, o editor deve iniciar com o comportamento anterior.");
            await repo.DefinirPadraoCSharpAsync(caminho, null);
            Verificar(!File.Exists(caminho), "Desativar um padrão ausente não precisa criar arquivo.");

            await repo.SalvarAsync(perfil, caminho);
            var exportado = File.ReadAllText(caminho);
            Verificar(await repo.CarregarPadraoCSharpAsync(caminho) is null && !exportado.Contains("PadraoCSharpAtivo"),
                "Salvar ou exportar um perfil normal não deve ativá-lo nas próximas janelas.");

            await repo.DefinirPadraoCSharpAsync(caminho, perfil);
            perfil.ObterCategoria("texto")!.DefinirEstiloPadrao(new(corHex: "#998877"));
            var ativo = await new RepositorioPerfilTipografiaJson().CarregarPadraoCSharpAsync(caminho);
            Verificar(ativo?.Nome == "Escolhido" && ativo.ObterEstiloEfetivo("texto")?.CorHex == "#115577",
                "Uma nova instância deve recuperar a cópia que foi explicitamente ativada.");

            using (var cancelamento = new CancellationTokenSource())
            {
                cancelamento.Cancel();
                try
                {
                    await repo.DefinirPadraoCSharpAsync(caminho, null, cancelamento.Token);
                    throw new InvalidOperationException("Uma desativação cancelada foi gravada.");
                }
                catch (OperationCanceledException) { }
            }
            Verificar(await repo.CarregarPadraoCSharpAsync(caminho) is not null,
                "Uma desativação cancelada deve preservar o padrão ativo.");

            await repo.DefinirPadraoCSharpAsync(caminho, null);
            Verificar(await repo.CarregarPadraoCSharpAsync(caminho) is null
                && (await repo.CarregarAsync(caminho))?.ObterEstiloEfetivo("texto")?.CorHex == "#115577",
                "Desativar deve manter uma cópia importável do perfil anterior.");

            const string corrompido = "{";
            await File.WriteAllTextAsync(caminho, corrompido);
            try
            {
                await repo.DefinirPadraoCSharpAsync(caminho, null);
                throw new InvalidOperationException("Arquivo ilegível foi aceito.");
            }
            catch (JsonException) { }
            Verificar(await File.ReadAllTextAsync(caminho) == corrompido,
                "Uma falha na leitura deve preservar o arquivo existente.");
        }
        finally { diretorio.Delete(recursive: true); }
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
