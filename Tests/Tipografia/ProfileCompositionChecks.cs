using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

internal static class ProfileCompositionChecks
{
    public static async Task RunAsync()
    {
        var perfilBase = PerfilTipografia.CriarVazio("Base")
            .AdicionarOuAtualizarCategoria(new("texto", "Texto", estiloPadrao:
                new(familiaFonte: "Consolas", tamanhoFonte: 14, corHex: "#AABBCC", italico: true)))
            .AdicionarOuAtualizarCategoria(new("comentario", "Comentário"))
            .DefinirEstiloPersonalizado("texto", new(pesoFonte: "Bold", corFundoHex: "#AA334455"))
            .MapearElementoRoslyn(ElementoSintaticoCSharp.PalavraChave, "texto")
            .MapearElementoRoslyn(ElementoSintaticoCSharp.ComentarioLinha, "comentario")
            .AdicionarOuAtualizarRegraManual(new("todo", "comentario", "TODO"))
            .AdicionarOuAtualizarRegraManual(new("nota", "comentario", "NOTE"));
        var camada = PerfilTipografia.CriarVazio("Overlay", usarAnaliseRoslyn: false)
            .AdicionarOuAtualizarCategoria(new("TEXTO", "Texto superior", estiloPadrao:
                new(corHex: "#112233", italico: false), prioridade: 15, ativa: false))
            .AdicionarOuAtualizarCategoria(new("etiqueta", "Etiqueta", estiloPadrao: new(tachado: true)))
            .DefinirEstiloPersonalizado("texto", new(corFundoHex: "#00000000"))
            .MapearElementoRoslyn(ElementoSintaticoCSharp.PalavraChave, "etiqueta")
            .AdicionarOuAtualizarRegraManual(new("todo", "etiqueta", "FIXME", ativa: false))
            .AdicionarOuAtualizarRegraManual(new("alerta", "etiqueta", "WARN"));

        var resultado = CompositorPerfisTipografia.Sobrepor(perfilBase, camada);
        var categoria = resultado.ObterCategoria("texto")!;
        Verificar(resultado.Nome == "Base" && !resultado.UsarAnaliseRoslyn && !categoria.Ativa && categoria.Prioridade == 15,
            "O resultado deve manter o nome da base e adotar a configuração da camada superior.");
        Verificar(categoria.EstiloPadrao is { FamiliaFonte: "Consolas", TamanhoFonte: 14, PesoFonte: "Bold",
            CorHex: "#112233", Italico: false, CorFundoHex: "#00000000" },
            "A fusão deve preservar propriedades herdadas e aceitar false e fundo transparente como sobrescritas.");
        Verificar(resultado.MapeamentosRoslyn[ElementoSintaticoCSharp.PalavraChave].Valor == "etiqueta"
            && resultado.MapeamentosRoslyn[ElementoSintaticoCSharp.ComentarioLinha].Valor == "comentario",
            "Somente os mapeamentos presentes na sobreposição devem substituir os da base.");
        Verificar(resultado.RegrasManuais.Select(regra => regra.Id).SequenceEqual(["nota", "todo", "alerta"])
            && resultado.RegrasManuais[1] is { Ativa: false, PadraoRegex: "FIXME" },
            "As regras superiores devem prevalecer por ID e manter ordem estável.");

        categoria.DefinirAtiva(true);
        resultado.RegrasManuais[1].DefinirAtiva(true);
        perfilBase.ObterCategoria("texto")!.DefinirEstiloPadrao(new(tamanhoFonte: 30));
        Verificar(!camada.ObterCategoria("texto")!.Ativa && !camada.RegrasManuais[0].Ativa
            && perfilBase.RegrasManuais[0].PadraoRegex == "TODO" && resultado.ObterEstiloEfetivo("texto")?.TamanhoFonte == 14,
            "Alterar a composição ou as entradas deve preservar a independência dos perfis.");

        var proximaCamada = PerfilTipografia.CriarVazio("Ajuste")
            .AdicionarOuAtualizarCategoria(new("texto", "Texto", estiloPadrao: new(tamanhoFonte: 18)));
        var revisado = CompositorPerfisTipografia.Sobrepor(resultado, proximaCamada);
        Verificar(revisado.ObterEstiloEfetivo("texto") is { TamanhoFonte: 18, CorHex: "#112233", Italico: false },
            "Uma nova sobreposição deve combinar somente as propriedades fornecidas.");

        var diretorio = Directory.CreateTempSubdirectory();
        try
        {
            var repositorio = new RepositorioPerfilTipografiaJson();
            var caminho = Path.Combine(diretorio.FullName, "composto.json");
            await repositorio.SalvarAsync(revisado, caminho);
            var carregado = await repositorio.CarregarAsync(caminho);
            Verificar(carregado?.ObterEstiloEfetivo("texto") == revisado.ObterEstiloEfetivo("texto")
                && carregado?.RegrasManuais.Select(regra => regra.Id).SequenceEqual(["nota", "todo", "alerta"]) == true,
                "O JSON exportado deve manter estilos e ordem das regras da composição.");
        }
        finally { diretorio.Delete(recursive: true); }
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
