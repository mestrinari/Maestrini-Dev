using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.Css;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.Json;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class PreviewProviderChecks
{
    public static void Run()
    {
        using var roslyn = new ClassificadorBloqueado();
        var servico = new ServicoClassificacaoTipografia(
            [roslyn, new ClassificadorJson(), new ClassificadorCss(), new ClassificadorJavaScript(), new ClassificadorMarkdown()],
            new MotorRegrasManuaisRegex());
        var perfil = PerfilTipografia.CriarVazio("Prévia", usarAnaliseRoslyn: false)
            .AdicionarOuAtualizarCategoria(new("texto", "Texto"))
            .AdicionarOuAtualizarRegraManual(new("literal", "texto", "TODO", linguagens: ["JSON"], regiao: RegiaoCodigo.TextoLiteral))
            .AdicionarOuAtualizarRegraManual(new("comentario", "texto", "TODO", linguagens: ["CSS", "TSX", "C#", "Markdown"],
                regiao: RegiaoCodigo.Comentario));

        foreach (var (linguagem, texto, regra) in new[]
        {
            ("JSON", """{"x":"TODO"}""", "literal"),
            ("CSS", "/* TODO */", "comentario"),
            ("TSX", "const App = <>{/* TODO */}</>;", "comentario")
        })
        {
            var resultado = servico.Classificar(new(texto, linguagem, 1), perfil);
            Verificar(resultado.Trechos.Single(trecho => trecho.Origem == OrigemClassificacao.RegraManual).RegraId == regra
                && resultado.DiagnosticosRegras.Count == 0, $"{linguagem} deve fornecer regiões com Roslyn desativado.");
        }

        var markdown = servico.Classificar(new("# TODO", "Markdown", 2), perfil);
        Verificar(markdown.Trechos.Single().Origem == OrigemClassificacao.MarkdownSintatico
            && markdown.DiagnosticosRegras.Single().Motivo == MotivoDiagnosticoRegra.RegioesIndisponiveis,
            "Markdown deve produzir destaque sem simular regiões indisponíveis.");
        var csharp = servico.Classificar(new("// TODO", "C#", 3), perfil);
        Verificar(csharp.Trechos.Count == 0 && csharp.DiagnosticosRegras.Single().Motivo == MotivoDiagnosticoRegra.RegioesIndisponiveis
            && roslyn.Solicitacoes.IsEmpty, "A caixa de Roslyn deve continuar controlando a análise C#.");
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
