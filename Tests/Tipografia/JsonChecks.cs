using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Infraestrutura.Json;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class JsonChecks
{
    public static void Run()
    {
        const string texto = """
            {
              "🧪\"nome"
                : "TODO \" : false // ainda é texto",
              /* TODO: [33] e "falso": true */
              "preço": -12.30e+4,
              "itens": [true, false, null, 0, truex, 01],
              // TODO
              "rascunho": "TODO sem fechamento
              "depois": 2
            }
            """;
        var classificador = new ClassificadorJson();
        var servico = new ServicoClassificacaoTipografia([classificador], new MotorRegrasManuaisRegex());
        var perfil = PerfilTipografia.CriarVazio("JSON")
            .AdicionarOuAtualizarCategoria(new("teste", "Teste"));
        perfil.AdicionarOuAtualizarRegraManual(new("comentario", "teste", "TODO", regiao: RegiaoCodigo.Comentario));
        var resultado = servico.Classificar(new(texto, "JSON", 1), perfil);

        Verificar(Textos(ClassificadorJson.CategoriaPropriedade).SequenceEqual([
            "\"🧪\\\"nome\"", "\"preço\"", "\"itens\"", "\"rascunho\"", "\"depois\""
        ]), "Devem ser reconhecidas as chaves escapadas, Unicode e com dois-pontos na linha seguinte.");
        Verificar(Textos("Números").SequenceEqual(["-12.30e+4", "0", "2"]),
            "Sinal e expoente pertencem ao número, enquanto zeros à esquerda e números em comentários não são destacados.");
        Verificar(Textos("Palavras-chave").SequenceEqual(["true", "false", "null"]),
            "Somente os literais JSON autônomos devem ser reconhecidos.");
        Verificar(Textos(ClassificadorJson.CategoriaTexto).Contains("\"TODO sem fechamento"),
            "O destaque deve acompanhar uma string ainda em digitação.");
        Verificar(Textos("Operadores").Contains(":") && !Textos("Operadores").Contains("/"),
            "Pontuação JSON deve ser reconhecida fora de strings e comentários.");
        Verificar(resultado.Trechos.Count(trecho => trecho.Origem == OrigemClassificacao.RegraManual) == 2
            && resultado.Regioes.Count(regiao => regiao.Tipo == RegiaoCodigo.Comentario) == 2,
            "As regras de comentário devem atuar apenas nos dois comentários do rascunho.");

        var inicioChave = texto.IndexOf("\"🧪", StringComparison.Ordinal);
        Verificar(resultado.ObterTrechosNoIntervalo(inicioChave, inicioChave + 1)
            .Select(trecho => trecho.CategoriaId.Valor)
            .SequenceEqual([ClassificadorJson.CategoriaTexto, ClassificadorJson.CategoriaPropriedade]),
            "O estilo de propriedade deve prevalecer sobre o de string.");
        Verificar(classificador.Classificar(texto, "JS", perfil).Trechos.Count == 0,
            "O classificador deve ficar restrito a JSON.");
        Verificar(classificador.Classificar("/* em edição\n42", "JSON", perfil).Trechos.Single()
            .CategoriaId.Valor == ClassificadorJson.CategoriaComentario, "Um comentário aberto deve conter o restante do rascunho.");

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
