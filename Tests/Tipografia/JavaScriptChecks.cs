using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class JavaScriptChecks
{
    public static void Run()
    {
        const string texto = """
            #!/usr/bin/env node
            interface Modelo { readonly total: number }
            const total = 0xFFn + 0b10 + 12_000.5e-2 + .5;
            /*
              TODO function oculto() { return 42 }
            */
            const padrão = /[a/b]\/\/TODO/g;
            if (ok) /TODO/.test(alvo);
            const razão = total / 2 / 3;
            const mensagem = `TODO
            ${obj?.calcular({ x: `texto ${1 + 2}` })}
            fim`;
            const valor = "TODO // comentário falso";
            const incompleto = 'texto ainda
            const após = 7;
            """;
        var classificador = new ClassificadorJavaScript();
        var perfil = PerfilTipografia.CriarVazio("TypeScript").AdicionarOuAtualizarCategoria(new("teste", "Teste"));
        perfil.AdicionarOuAtualizarRegraManual(new("comentario", "teste", "TODO", regiao: RegiaoCodigo.Comentario));
        var servico = new ServicoClassificacaoTipografia([classificador], new MotorRegrasManuaisRegex());
        var resultado = servico.Classificar(new(texto, "SCHEMA.TS", 1), perfil);

        Verificar(Textos("Palavras-chave").Contains("interface") && Textos("Palavras-chave").Contains("readonly")
            && Textos("Palavras-chave").Contains("number") && !Textos("Palavras-chave").Contains("return"),
            "Palavras-chave TypeScript devem ser distinguidas de texto de comentários.");
        Verificar(Textos("Números").SequenceEqual(["0xFFn", "0b10", "12_000.5e-2", ".5", "2", "3", "1", "2", "7"]),
            "Os números devem preservar a notação e continuar após uma string incompleta.");
        Verificar(Textos("Propriedades e métodos").SequenceEqual(["test", "calcular"])
            && Textos("Tipos e classes").SequenceEqual(["Modelo"]),
            "Chamadas, membros e classes devem continuar acessíveis às preferências existentes.");
        var construtor = servico.Classificar(new("new Modelo()", "JS", 2), perfil);
        Verificar(construtor.ObterTrechosNoIntervalo(4, 10).Select(trecho => trecho.CategoriaId.Valor)
            .SequenceEqual(["Tipos e classes", "Propriedades e métodos"]),
            "Uma chamada de construtor deve combinar o estilo de tipo com o estilo de chamada.");
        Verificar(Textos("Strings").Contains(@"/[a/b]\/\/TODO/g") && Textos("Strings").Contains("/TODO/")
            && Textos("Operadores").Count(trecho => trecho == "/") == 2,
            "Literais Regex precisam de escopo próprio e operadores de divisão devem permanecer distintos.");
        Verificar(Textos("Strings").Contains("`TODO\n${") && Textos("Strings").Contains("`texto ${") && Textos("Strings").Contains("}\nfim`"),
            "Templates multilinha e aninhados devem classificar os segmentos de texto e suas expressões.");
        Verificar(resultado.Regioes.Count(regiao => regiao.Tipo == RegiaoCodigo.Comentario) == 2
            && resultado.Trechos.Count(trecho => trecho.Origem == OrigemClassificacao.RegraManual) == 1,
            "Marcadores de comentários não devem ser detectados em strings, templates ou Regex.");
        Verificar(classificador.Classificar("interface", "JS", perfil).Trechos.Count == 0
            && classificador.Classificar("interface", "JSX", perfil).Trechos.Count == 0
            && classificador.Classificar("interface", "TSX", perfil).Trechos.Single().CategoriaId.Valor == "Palavras-chave",
            "Palavras-chave TypeScript devem ser classificadas somente nos dialetos TypeScript.");
        Verificar(classificador.Classificar("/* aberto\n42", "JS", perfil).Trechos.Single().CategoriaId.Valor == "Comentários",
            "Um comentário aberto deve cobrir o restante do rascunho.");
        const string templateAberto = "`prévia\n// 42";
        var trechoAberto = classificador.Classificar(templateAberto, "TS", perfil).Trechos.Single();
        Verificar(trechoAberto.CategoriaId.Valor == "Strings" && trechoAberto.Intervalo.Fim == templateAberto.Length,
            "Um template aberto deve preservar o conteúdo multilinha enquanto está sendo digitado.");

        string[] Textos(string categoria) => resultado.Trechos
            .Where(trecho => trecho.CategoriaId.Valor == categoria)
            .Select(trecho => texto[trecho.Intervalo.Inicio..trecho.Intervalo.Fim].Replace("\r\n", "\n"))
            .ToArray();
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
