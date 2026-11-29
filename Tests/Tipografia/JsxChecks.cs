using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class JsxChecks
{
    public static void Run()
    {
        const string texto = """
            const identidade = <T,>(x: T) => x;
            const identidade2 = <T extends Obj<T>>(x: T) => x;
            const identidade3 = <const T,>(x: T) => x;
            const comparacao = a < b && a<<b;
            const view = <>
                {/* TODO real */}
                <UI.Lista<Array<Item>> disabled data-id="true /* TODO literal */" {...props}
                  render={n => <UI.Filho nome={`item-${n}`} />}>
                  https://site.test/TODO
                  {ok ? <span>{obj?.metodo(2)}</span> : null}
                  <svg:path xml:lang='pt' />
                </UI.Lista>
            </>;
            const botao = <Botao extends ativo />;
            const depois = 42;
            """;
        var classificador = new ClassificadorJavaScript();
        var perfil = PerfilTipografia.CriarVazio("TSX").AdicionarOuAtualizarCategoria(new("teste", "Teste"));
        perfil.AdicionarOuAtualizarRegraManual(new("comentario", "teste", "TODO", regiao: RegiaoCodigo.Comentario));
        var servico = new ServicoClassificacaoTipografia([classificador], new MotorRegrasManuaisRegex());
        var resultado = servico.Classificar(new(texto, "TSX", 1), perfil);
        Verificar(Textos(ClassificadorJavaScript.CategoriaTag).SequenceEqual(
            ["<>", "<UI.Lista", "<UI.Filho", "<span", "</span", "<svg:path", "</UI.Lista", "</>", "<Botao"]),
            "Tags qualificadas, elementos aninhados e fragmentos devem ser distinguidos de genéricos e operadores.");
        Verificar(Textos(ClassificadorJavaScript.CategoriaAtributo).SequenceEqual(
            ["disabled", "data-id", "render", "nome", "xml:lang", "extends", "ativo"]),
            "Atributos com hífen, namespace ou sem valor devem ser classificados somente na tag.");
        Verificar(Textos("Números").SequenceEqual(["2", "42"]) && Textos("Propriedades e métodos").Contains("metodo"),
            "Expressões JSX e código após o fechamento devem continuar usando o classificador JavaScript.");
        Verificar(Textos("Comentários").SequenceEqual(["/* TODO real */"])
            && Textos("Strings").Any(trecho => trecho.Contains("https://site.test/TODO"))
            && resultado.Trechos.Count(trecho => trecho.Origem == OrigemClassificacao.RegraManual) == 1,
            "Somente um comentário dentro de expressão JSX deve ativar a regra de comentário.");

        const string incompleto = """const p = <Painel data-id="rascunho""";
        var rascunho = classificador.Classificar(incompleto, "JSX", perfil);
        Verificar(rascunho.Trechos.Any(trecho => trecho.CategoriaId.Valor == ClassificadorJavaScript.CategoriaAtributo)
            && rascunho.Regioes.Single().Intervalo.Fim == incompleto.Length,
            "Atributo incompleto deve continuar destacado até o fim do rascunho.");
        Verificar(!classificador.Classificar(incompleto, "JS", perfil).Trechos.Any(EhTag),
            "O dialeto JavaScript deve tratar código fora de JSX pelo fluxo existente.");

        string[] Textos(string categoria) => resultado.Trechos
            .Where(trecho => trecho.CategoriaId.Valor == categoria)
            .Select(trecho => texto[trecho.Intervalo.Inicio..trecho.Intervalo.Fim])
            .ToArray();
    }

    private static bool EhTag(TrechoClassificado trecho) => trecho.CategoriaId.Valor == ClassificadorJavaScript.CategoriaTag;

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
