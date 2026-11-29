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

        string[] Textos(string categoria) => trechos
            .Where(trecho => trecho.CategoriaId.Valor == categoria)
            .Select(trecho => texto[trecho.Intervalo.Inicio..trecho.Intervalo.Fim])
            .ToArray();
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
