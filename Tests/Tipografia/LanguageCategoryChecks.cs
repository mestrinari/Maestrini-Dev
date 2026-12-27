using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.Css;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.Json;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;

internal static class LanguageCategoryChecks
{
    public static void Run()
    {
        var verificacoes = new (IClassificadorCodigo Classificador, string Linguagem, string Texto)[]
        {
            (new ClassificadorMarkdown(), "TXTToMarkdown", "# Um [link](destino) e `código`"),
            (new ClassificadorCss(), "CSS", """@media (min-width: 10px) { --a: "x"; /* comentário */ }"""),
            (new ClassificadorJson(), "JSON", """{"chave":true,"valor":42} /* comentário */"""),
            (new ClassificadorJavaScript(), "TEST.TS", """const Tipo = calcular(1) + "texto"; // exemplo"""),
            (new ClassificadorJavaScript(), "TSX", """const Tipo = calcular(1) + "texto"; const View = <Card data-id="v"/>; // exemplo""")
        };
        var classificadores = verificacoes.Select(verificacao => verificacao.Classificador).ToArray();
        foreach (var (classificador, linguagem, texto) in verificacoes)
        {
            var perfil = PerfilTipografia.CriarVazio(linguagem);
            var incluidos = FabricaPerfilTipografia.AdicionarCategoriasAusentes(perfil, linguagem, classificadores);
            var produzidas = classificador.Classificar(texto, linguagem, perfil).Trechos.Select(trecho => trecho.CategoriaId).ToHashSet();
            var cadastradas = perfil.Categorias.Where(categoria => categoria.Origem != OrigemClassificacao.Base)
                .Select(categoria => categoria.Id).ToHashSet();
            Verificar(produzidas.SetEquals(cadastradas) && incluidos.Categorias == produzidas.Count + 1 && incluidos.Mapeamentos == 0,
                $"As categorias de {linguagem} devem usar os mesmos IDs que chegam ao editor.");
            Verificar(FabricaPerfilTipografia.AdicionarCategoriasAusentes(perfil, linguagem, classificadores) == (0, 0),
                $"Cadastrar {linguagem} duas vezes deve manter o perfil estável.");
        }

        var personalizado = PerfilTipografia.CriarVazio("Personalizado", usarAnaliseRoslyn: false)
            .AdicionarOuAtualizarCategoria(new("personalizada", "Personalizada"))
            .AdicionarOuAtualizarCategoria(new("links markdown", "Meus links", estiloPadrao: new(corHex: "#123456"), ativa: false))
            .MapearElementoRoslyn(ElementoSintaticoCSharp.PalavraChave, "personalizada")
            .AdicionarOuAtualizarRegraManual(new("minha-regra", "personalizada", "TODO"));
        FabricaPerfilTipografia.AdicionarCategoriasAusentes(personalizado, "Markdown", classificadores);
        Verificar(personalizado.ObterCategoria(ClassificadorMarkdown.CategoriaLink) is { NomeExibicao: "Meus links",
            Ativa: false, EstiloPadrao.CorHex: "#123456" }, "Categorias existentes devem conservar nome, estilo e ativação.");
        var csharp = FabricaPerfilTipografia.AdicionarCategoriasAusentes(personalizado, "CS", classificadores);
        Verificar(csharp.Mapeamentos > 0
            && personalizado.MapeamentosRoslyn[ElementoSintaticoCSharp.PalavraChave].Valor == "personalizada"
            && personalizado.RegrasManuais.Single().Id == "minha-regra" && !personalizado.UsarAnaliseRoslyn,
            "O catálogo C# deve preencher lacunas e preservar mapeamentos, regras e opções existentes.");
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
