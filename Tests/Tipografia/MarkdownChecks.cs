using Markdig;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class MarkdownChecks
{
    public static void Run()
    {
        var classificador = new ClassificadorMarkdown();
        var servico = new ServicoClassificacaoTipografia([classificador], new MotorRegrasManuaisRegex());
        var perfil = PerfilTipografia.CriarVazio("Markdown");
        perfil.AdicionarOuAtualizarCategoria(new("teste", "Teste", GrupoCategoria.RegraManual, new()));
        perfil.AdicionarOuAtualizarRegraManual(new("codigo", "teste", "TODO", regiao: RegiaoCodigo.Codigo));
        perfil.AdicionarOuAtualizarRegraManual(new("geral", "teste", "TODO", regiao: RegiaoCodigo.Qualquer));

        const string titulo = "# 🧪 [guia][ref] e ``x`y``";
        const string bloco = "```cs\r\n# Isto é código\r\n[texto](url)\r\n```";
        const string literal = """\# literal e \`literal\`""";
        var texto = $"{titulo}\r\n\r\nTítulo alternativo\r\n==================\r\n\r\n{bloco}" +
            $"\r\n\r\n{literal}\r\n\r\n[ref]: https://example.invalid\r\n\r\nTODO";
        var resultado = servico.Classificar(new InstantaneoDocumento(texto, "TXTToMarkdown", 1), perfil);
        var trechos = resultado.Trechos.Where(trecho => trecho.Origem == OrigemClassificacao.MarkdownSintatico).ToArray();
        var cabecalhos = Textos(ClassificadorMarkdown.CategoriaCabecalho);
        var vinculos = Textos(ClassificadorMarkdown.CategoriaLink);
        var codigos = Textos(ClassificadorMarkdown.CategoriaCodigo);

        Verificar(cabecalhos.Length == 2 && cabecalhos[0] == titulo
            && cabecalhos[1].StartsWith("Título alternativo"), "Devem existir dois títulos reais, inclusive Setext.");
        Verificar(vinculos.SequenceEqual(["[guia][ref]"]), "O único link real é a referência Unicode no título.");
        Verificar(codigos.SequenceEqual(["``x`y``", bloco]), "Código inline e bloco cercado devem manter as posições da fonte.");

        var aninhado = texto.IndexOf("[guia]", StringComparison.Ordinal);
        Verificar(resultado.ObterTrechosNoIntervalo(aninhado, aninhado + 1).Select(trecho => trecho.CategoriaId.Valor)
            .SequenceEqual([ClassificadorMarkdown.CategoriaCabecalho, ClassificadorMarkdown.CategoriaLink]),
            "O estilo do link deve prevalecer sobre o estilo do título onde se cruzam.");
        Verificar(resultado.Trechos.Count(trecho => trecho.Origem == OrigemClassificacao.RegraManual) == 1,
            "O Markdown deve aplicar a regra geral e ignorar a regra restrita a código.");
        Verificar(!classificador.SuportaLinguagem("CS")
            && classificador.Classificar(texto, "CS", perfil).Trechos.Count == 0,
            "O classificador Markdown não deve afetar o C#.");

        const string incompleto = "```js\n# edição em andamento";
        var emEdicao = classificador.Classificar(incompleto, ".md", perfil).Trechos.Single();
        Verificar(emEdicao.CategoriaId.Valor == ClassificadorMarkdown.CategoriaCodigo && emEdicao.Intervalo.Fim == incompleto.Length,
            "Um bloco ainda sem fechamento deve classificar o conteúdo até o fim do texto.");
        var html = Markdown.ToHtml("<b>literal</b>", ClassificadorMarkdown.Pipeline);
        Verificar(html.Contains("&lt;b&gt;literal&lt;/b&gt;"), "A prévia deve continuar escapando HTML bruto.");
        VerificarEstilosDeLeitura();
        VerificarPreparacaoDeLeitura();
        VerificarDestinosInternos();

        string[] Textos(string categoria) => trechos
            .Where(trecho => trecho.CategoriaId.Valor == categoria)
            .Select(trecho => texto[trecho.Intervalo.Inicio..trecho.Intervalo.Fim])
            .ToArray();
    }

    private static void VerificarDestinosInternos()
    {
        var documento = PreparadorLeituraMarkdown.Preparar("""
            [Unicode](#vis%C3%A3o-geral) [Primeiro](#resumo) [Segundo](#resumo-1)
            [Ausente](#inexistente) [Maiúscula](#RESUMO) [Remoto](https://example.invalid/#resumo)
            [Arquivo](outra.md#resumo) [Vazio](#)

            ## Visão geral

            > ## Resumo

            ## Resumo
            """, default);
        var links = documento.DocumentNode.SelectNodes("//a")!;
        var resultados = links.ToDictionary(no => no.InnerText, PreparadorLeituraMarkdown.ObterDestinoInterno);
        Verificar(resultados["Unicode"] == "visão-geral" && resultados["Primeiro"] == "resumo" && resultados["Segundo"] == "resumo-1",
            "Os fragmentos Unicode e os títulos repetidos devem resolver para seus próprios destinos.");
        Verificar(resultados.Where(item => item.Key is "Ausente" or "Maiúscula" or "Remoto" or "Arquivo" or "Vazio")
            .All(item => item.Value is null), "Fragmentos inválidos, arquivos e URLs devem permanecer inertes.");
    }

    private static void VerificarPreparacaoDeLeitura()
    {
        var documento = PreparadorLeituraMarkdown.Preparar(
            "# Título\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n<b>Literal</b>\n\n> ## Resumo\n\n## Resumo\n\n```\n# Código\n```", default);
        Verificar(documento.DocumentNode.SelectSingleNode("//h1")?.InnerText == "Título"
            && documento.DocumentNode.SelectSingleNode("//table") is not null
            && documento.DocumentNode.SelectSingleNode("//b") is null,
            "A preparação preserva a estrutura e mantém HTML bruto como texto.");
        Verificar(documento.DocumentNode.SelectNodes("//h2")?.Select(item => item.InnerText).SequenceEqual(["Resumo", "Resumo"]) == true
            && documento.DocumentNode.SelectSingleNode("//blockquote/h2") is not null
            && documento.DocumentNode.SelectNodes("//h1")?.Count == 1,
            "O parser deve preservar títulos repetidos e aninhados, identificando a cerca de código como texto.");

        using var cancelamento = new CancellationTokenSource();
        cancelamento.Cancel();
        try
        {
            _ = PreparadorLeituraMarkdown.Preparar("# Cancelado", cancelamento.Token);
            throw new InvalidOperationException("O preparo cancelado foi executado.");
        }
        catch (OperationCanceledException) { }
    }

    private static void VerificarEstilosDeLeitura()
    {
        var perfil = PerfilTipografia.CriarVazio("Leitura");
        Verificar(EstilosLeituraMarkdown.Criar(perfil) is null, "Um perfil sem estilos de leitura deve manter a apresentação padrão.");
        perfil.AdicionarOuAtualizarCategoria(new(PerfilTipografia.IdCategoriaTextoComum, "Texto",
            estiloPadrao: new(tamanhoFonte: 16, sublinhado: true, corFundoHex: "#556677")));
        perfil.AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaCabecalho, "Título",
            estiloPadrao: new(tamanhoFonte: 24, corHex: "#112233")));
        perfil.AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaLink, "Link",
            estiloPadrao: new(corHex: "#334455", italico: true)));
        perfil.AdicionarOuAtualizarCategoria(new(ClassificadorMarkdown.CategoriaCodigo, "Código",
            estiloPadrao: new(corHex: "#445566", sublinhado: false, corFundoHex: "#00000000")));
        var estilos = EstilosLeituraMarkdown.Criar(perfil)!;
        Verificar(estilos.Obter(false, false, false) is { TamanhoFonte: 16, Sublinhado: true },
            "O texto comum deve receber seu estilo base.");
        Verificar(estilos.Obter(true, true, false) is { TamanhoFonte: 24, CorHex: "#334455", Italico: true },
            "Um link dentro de um título deve manter o tamanho do título e aplicar a cor do link.");
        Verificar(estilos.Obter(true, true, true) is { TamanhoFonte: 24, CorHex: "#445566", Italico: true,
            Sublinhado: false, CorFundoHex: "#00000000" }, "Código aninhado deve aplicar as últimas propriedades e desativações explícitas.");
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
