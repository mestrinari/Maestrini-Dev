using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.Css;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class CssChecks
{
    public static void Run()
    {
        const string texto = """
            @media (min-width: 10em) {
              .--classe, #fff {
                --tema: -.5rem;
                --métrica: 1e2px;
                --\31 sombra: 50%;
                color: var(--tema);
                content: "--texto \"/* não é comentário */ TODO";
                background: URL(https://local.invalid/theme--url/42.svg);
                mask: url("imagem (2).svg");
                /* comentário
                   --ignorar: 123; TODO */
                margin: +2px;
              }
            }
            """;
        var classificador = new ClassificadorCss();
        var perfil = PerfilTipografia.CriarVazio("CSS").AdicionarOuAtualizarCategoria(new("teste", "Teste"));
        perfil.AdicionarOuAtualizarRegraManual(new("comentario", "teste", "TODO", regiao: RegiaoCodigo.Comentario));
        var servico = new ServicoClassificacaoTipografia([classificador], new MotorRegrasManuaisRegex());
        var resultado = servico.Classificar(new(texto, "CSS", 1), perfil);

        Verificar(Textos(ClassificadorCss.CategoriaVariavel).SequenceEqual(["--tema", "--métrica", """--\31 sombra""", "--tema"]),
            "Variáveis em declarações e referências devem preservar os escapes e limites do identificador.");
        Verificar(Textos("Números").SequenceEqual(["10em", "-.5rem", "1e2px", "50%", "+2px"]),
            "Dimensões, expoentes e percentuais devem ser classificados fora de comentários, cores, strings e URLs.");
        Verificar(Textos("Palavras-chave").SequenceEqual(["@media"]), "A diretiva CSS deve manter o prefixo @.");
        Verificar(Textos("Strings").Length == 3 && Textos("Comentários").Single().Contains("--ignorar")
            && resultado.Trechos.Count(trecho => trecho.Origem == OrigemClassificacao.RegraManual) == 1,
            "Strings e URLs não devem ser confundidas com comentários e regras de comentário devem respeitar múltiplas linhas.");
        Verificar(resultado.Regioes.Count(regiao => regiao.Tipo == RegiaoCodigo.TextoLiteral) == 3,
            "O serviço deve registrar strings e URLs como literais.");

        const string aberto = "/* aberto\n--rascunho: 42px";
        var trechoAberto = classificador.Classificar(aberto, "CSS", perfil).Trechos.Single();
        Verificar(trechoAberto.CategoriaId.Valor == "Comentários" && trechoAberto.Intervalo.Comprimento == aberto.Length,
            "Um comentário CSS aberto deve cobrir o restante do rascunho.");
        var literalAberto = classificador.Classificar("content: '--ignorar\n--ativo: 5px", "CSS", perfil).Trechos;
        Verificar(literalAberto.Count(trecho => trecho.CategoriaId.Valor == ClassificadorCss.CategoriaVariavel) == 1,
            "Uma string quebrada por nova linha deve permitir classificar a linha seguinte.");
        Verificar(!classificador.SuportaLinguagem("JSON"), "O classificador CSS não deve ser usado em JSON.");

        string[] Textos(string categoria) => resultado.Trechos
            .Where(trecho => trecho.CategoriaId.Valor == categoria)
            .Select(trecho => texto[trecho.Intervalo.Inicio..trecho.Intervalo.Fim])
            .ToArray();
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
