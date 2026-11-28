using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Windows;

namespace MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;

/// <summary>
/// Catálogo completo de todas as peças individuais de <see cref="Rx"/> expostas para
/// seleção em tela no montador visual (quebra-cabeça) de expressões regulares.
/// </summary>
public static class CatalogoPecasRegex
{
    private static readonly DefinicaoPecaRegex[] TodasAsPecas = CriarCatalogo();
    private static readonly Dictionary<string, DefinicaoPecaRegex> PorId =
        TodasAsPecas.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<DefinicaoPecaRegex> Todas => TodasAsPecas;

    public static IReadOnlyList<DefinicaoPecaRegex> ObterPorGrupo(GrupoPecaRegex? grupo) =>
        grupo.HasValue
            ? TodasAsPecas.Where(p => p.Grupo == grupo.Value).ToArray()
            : TodasAsPecas;

    public static DefinicaoPecaRegex? ObterPorId(string id) =>
        !string.IsNullOrWhiteSpace(id) && PorId.TryGetValue(id.Trim(), out var peca) ? peca : null;

    private static DefinicaoPecaRegex[] CriarCatalogo()
    {
        var lista = new List<DefinicaoPecaRegex>
        {
            // --- Texto e Literais (peças parametrizadas) ---
            new(
                "texto-literal",
                GrupoPecaRegex.TextoELiterais,
                "Texto literal exato",
                "Encontra exatamente o texto digitado, escapando automaticamente símbolos especiais.",
                parametro =>
                {
                    if (string.IsNullOrEmpty(parametro))
                        throw new ArgumentException("Digite o texto literal para esta peça.");
                    return Rx.Literal(parametro);
                },
                precisaParametro: true,
                rotuloParametro: "Texto exato",
                exemploParametro: "Ex.: TODO ou public"),

            new(
                "lista-palavras",
                GrupoPecaRegex.TextoELiterais,
                "Lista de palavras inteiras (OU)",
                "Encontra qualquer uma das palavras informadas separadas por vírgula, com limite de palavra (\\b).",
                parametro =>
                {
                    var palavras = (parametro ?? string.Empty)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (palavras.Length == 0)
                        throw new ArgumentException("Informe uma ou mais palavras separadas por vírgula (ex.: TODO, FIXME, HACK).");
                    return Rx.Palavras(palavras);
                },
                precisaParametro: true,
                rotuloParametro: "Palavras separadas por vírgula",
                exemploParametro: "TODO, FIXME, HACK"),

            new(
                "classe-caracteres",
                GrupoPecaRegex.TextoELiterais,
                "Qualquer um destes caracteres [...]",
                "Aceita qualquer caractere presente no conjunto digitado.",
                parametro =>
                {
                    if (string.IsNullOrEmpty(parametro))
                        throw new ArgumentException("Digite ao menos um caractere para o conjunto [...].");
                    return Rx.Classe(parametro.ToCharArray());
                },
                precisaParametro: true,
                rotuloParametro: "Caracteres permitidos",
                exemploParametro: "Ex.: abc123_-"),

            new(
                "exceto-caracteres",
                GrupoPecaRegex.TextoELiterais,
                "Qualquer caractere EXCETO [^...]",
                "Aceita qualquer caractere que NÃO esteja no conjunto digitado.",
                parametro =>
                {
                    if (string.IsNullOrEmpty(parametro))
                        throw new ArgumentException("Digite ao menos um caractere para negar em [^...].");
                    return Rx.Exceto(parametro.ToCharArray());
                },
                precisaParametro: true,
                rotuloParametro: "Caracteres proibidos",
                exemploParametro: "Ex.: \"'\\r\\n"),

            new(
                "intervalo-caracteres",
                GrupoPecaRegex.TextoELiterais,
                "Intervalo de caracteres (ex.: a-z)",
                "Aceita caracteres entre o primeiro e o último caractere informados no formato inicio-fim.",
                parametro => CriarIntervalo(parametro, negar: false),
                precisaParametro: true,
                rotuloParametro: "Intervalo (inicio-fim)",
                exemploParametro: "Ex.: a-z ou 0-9"),

            new(
                "exceto-intervalo",
                GrupoPecaRegex.TextoELiterais,
                "Exceto intervalo de caracteres (ex.: ^0-9)",
                "Aceita qualquer caractere fora do intervalo inicio-fim.",
                parametro => CriarIntervalo(parametro, negar: true),
                precisaParametro: true,
                rotuloParametro: "Intervalo proibido (inicio-fim)",
                exemploParametro: "Ex.: 0-9"),

            // --- Caracteres ---
            Fixa("car-qualquer-exceto-lf", GrupoPecaRegex.Caracteres, "Qualquer caractere exceto LF (.)", "Qualquer caractere exceto quebra de linha LF.", Rx.Caracteres.QualquerExcetoLF),
            Fixa("car-qualquer-com-quebras", GrupoPecaRegex.Caracteres, "Qualquer caractere incluindo quebras ([\\s\\S])", "Qualquer caractere, inclusive quebras de linha.", Rx.Caracteres.QualquerIncluindoQuebras),
            Fixa("car-qualquer-exceto-crlf", GrupoPecaRegex.Caracteres, "Qualquer caractere exceto CR/LF ([^\\r\\n])", "Qualquer caractere na mesma linha.", Rx.Caracteres.QualquerExcetoCRLF),
            Fixa("car-letra-unicode", GrupoPecaRegex.Caracteres, "Letra Unicode (inclui acentos)", "Qualquer letra em qualquer idioma (\\p{L}).", Rx.Caracteres.LetraUnicode),
            Fixa("car-letra-maiuscula-unicode", GrupoPecaRegex.Caracteres, "Letra maiúscula Unicode", "Qualquer letra maiúscula incluindo acentuadas (\\p{Lu}).", Rx.Caracteres.LetraMaiusculaUnicode),
            Fixa("car-letra-minuscula-unicode", GrupoPecaRegex.Caracteres, "Letra minúscula Unicode", "Qualquer letra minúscula incluindo acentuadas (\\p{Ll}).", Rx.Caracteres.LetraMinusculaUnicode),
            Fixa("car-letra-ascii", GrupoPecaRegex.Caracteres, "Letra ASCII (A-Z ou a-z)", "Qualquer letra sem acento.", Rx.Caracteres.LetraAscii),
            Fixa("car-letra-maiuscula-ascii", GrupoPecaRegex.Caracteres, "Letra maiúscula ASCII (A-Z)", "Letra maiúscula de A até Z.", Rx.Caracteres.LetraMaiusculaAscii),
            Fixa("car-letra-minuscula-ascii", GrupoPecaRegex.Caracteres, "Letra minúscula ASCII (a-z)", "Letra minúscula de a até z.", Rx.Caracteres.LetraMinusculaAscii),
            Fixa("car-digito", GrupoPecaRegex.Caracteres, "Dígito (\\d)", "Qualquer dígito numérico.", Rx.Caracteres.Digito),
            Fixa("car-nao-digito", GrupoPecaRegex.Caracteres, "Não dígito (\\D)", "Qualquer caractere que não seja número.", Rx.Caracteres.NaoDigito),
            Fixa("car-digito-ascii", GrupoPecaRegex.Caracteres, "Dígito ASCII (0-9)", "Apenas dígitos de 0 a 9.", Rx.Caracteres.DigitoAscii),
            Fixa("car-letra-ou-digito-ascii", GrupoPecaRegex.Caracteres, "Letra ou dígito ASCII (A-Za-z0-9)", "Alfanumérico ASCII.", Rx.Caracteres.LetraOuDigitoAscii),
            Fixa("car-letra-ou-sublinhado", GrupoPecaRegex.Caracteres, "Letra ou sublinhado ([A-Za-z_])", "Início típico de identificadores de código.", Rx.Caracteres.LetraOuSublinhadoAscii),
            Fixa("car-identificador-ascii", GrupoPecaRegex.Caracteres, "Caractere de identificador ([A-Za-z0-9_])", "Letra, dígito ou sublinhado.", Rx.Caracteres.CaractereIdentificadorAscii),
            Fixa("car-hexadecimal", GrupoPecaRegex.Caracteres, "Dígito hexadecimal (0-9, A-F)", "Caractere hexadecimal.", Rx.Caracteres.Hexadecimal),
            Fixa("car-binario", GrupoPecaRegex.Caracteres, "Dígito binário (0 ou 1)", "Apenas 0 ou 1.", Rx.Caracteres.Binario),
            Fixa("car-octal", GrupoPecaRegex.Caracteres, "Dígito octal (0-7)", "Apenas dígitos de 0 a 7.", Rx.Caracteres.Octal),
            Fixa("car-nao-letra-ascii", GrupoPecaRegex.Caracteres, "Não letra ASCII ([^A-Za-z])", "Qualquer caractere exceto letras ASCII.", Rx.Caracteres.NaoLetraAscii),
            Fixa("car-ascii-imprimivel", GrupoPecaRegex.Caracteres, "ASCII imprimível (\\x20-\\x7E)", "Qualquer caractere visível da tabela ASCII.", Rx.Caracteres.AsciiImprimivel),
            Fixa("car-palavra", GrupoPecaRegex.Caracteres, "Caractere de palavra (\\w)", "Letra, número ou sublinhado.", Rx.Caracteres.Palavra),
            Fixa("car-nao-palavra", GrupoPecaRegex.Caracteres, "Não palavra (\\W)", "Qualquer caractere fora de \\w.", Rx.Caracteres.NaoPalavra),
            Fixa("car-marca-unicode", GrupoPecaRegex.Caracteres, "Marca combinante Unicode (\\p{M})", "Acentos e marcas combinantes.", Rx.Caracteres.MarcaUnicode),
            Fixa("car-simbolo-unicode", GrupoPecaRegex.Caracteres, "Símbolo Unicode (\\p{S})", "Símbolos matemáticos, moedas e emojis.", Rx.Caracteres.SimboloUnicode),
            Fixa("car-pontuacao-unicode", GrupoPecaRegex.Caracteres, "Pontuação Unicode (\\p{P})", "Qualquer sinal de pontuação Unicode.", Rx.Caracteres.PontuacaoUnicode),
            Fixa("car-controle-unicode", GrupoPecaRegex.Caracteres, "Caractere de controle (\\p{Cc})", "Caracteres de controle invisíveis.", Rx.Caracteres.ControleUnicode),
            Fixa("car-nulo", GrupoPecaRegex.Caracteres, "Caractere nulo (\\0)", "Byte nulo.", Rx.Caracteres.CaractereNulo),

            // --- Espaços e Quebras ---
            Fixa("esp-simples", GrupoPecaRegex.EspacosEQuebras, "Espaço simples (' ')", "Um espaço comum.", Rx.Espacos.Simples),
            Fixa("esp-tabulacao", GrupoPecaRegex.EspacosEQuebras, "Tabulação (\\t)", "Caractere TAB.", Rx.Espacos.Tabulacao),
            Fixa("esp-horizontal", GrupoPecaRegex.EspacosEQuebras, "Espaço ou TAB ([ \\t])", "Espaço horizontal sem quebrar linha.", Rx.Espacos.HorizontalAscii),
            Fixa("esp-branco", GrupoPecaRegex.EspacosEQuebras, "Qualquer espaço em branco (\\s)", "Espaço, TAB ou quebra de linha.", Rx.Espacos.Branco),
            Fixa("esp-nao-branco", GrupoPecaRegex.EspacosEQuebras, "Qualquer caractere não-espaço (\\S)", "Tudo que não for espaço em branco.", Rx.Espacos.NaoBranco),
            Fixa("esp-branco-sem-quebra", GrupoPecaRegex.EspacosEQuebras, "Espaço em branco na mesma linha", "Espaço Unicode sem incluir quebras de linha.", Rx.Espacos.BrancoSemQuebra),
            Fixa("esp-lf", GrupoPecaRegex.EspacosEQuebras, "Quebra de linha LF (\\n)", "Nova linha padrão Unix.", Rx.Espacos.QuebraLF),
            Fixa("esp-cr", GrupoPecaRegex.EspacosEQuebras, "Retorno de carro CR (\\r)", "Carriage Return.", Rx.Espacos.RetornoCR),
            Fixa("esp-crlf", GrupoPecaRegex.EspacosEQuebras, "Quebra Windows CRLF (\\r\\n)", "Nova linha padrão Windows.", Rx.Espacos.QuebraCRLF),
            Fixa("esp-quebra-qualquer", GrupoPecaRegex.EspacosEQuebras, "Qualquer quebra de linha", "CRLF, LF, CR ou quebras Unicode.", Rx.Espacos.QuebraQualquer),
            Fixa("esp-tab-vertical", GrupoPecaRegex.EspacosEQuebras, "Tabulação vertical (\\v)", "Vertical TAB.", Rx.Espacos.TabulacaoVertical),
            Fixa("esp-avanco-pagina", GrupoPecaRegex.EspacosEQuebras, "Avanço de página (\\f)", "Form Feed.", Rx.Espacos.AvancoPagina),

            // --- Pontos ---
            Fixa("pto-ponto-final", GrupoPecaRegex.Pontos, "Ponto final (.)", "Caractere ponto literal.", Rx.Pontos.PontoFinal),
            Fixa("pto-dois-pontos", GrupoPecaRegex.Pontos, "Dois pontos (:)", "Caractere dois pontos.", Rx.Pontos.DoisPontos),
            Fixa("pto-ponto-virgula", GrupoPecaRegex.Pontos, "Ponto e vírgula (;)", "Caractere ponto e vírgula.", Rx.Pontos.PontoEVirgula),
            Fixa("pto-virgula", GrupoPecaRegex.Pontos, "Vírgula (,)", "Caractere vírgula.", Rx.Pontos.Virgula),
            Fixa("pto-interrogacao", GrupoPecaRegex.Pontos, "Interrogação (?)", "Caractere interrogação literal.", Rx.Pontos.Interrogacao),
            Fixa("pto-exclamacao", GrupoPecaRegex.Pontos, "Exclamação (!)", "Caractere exclamação.", Rx.Pontos.Exclamacao),
            Fixa("pto-dois-pontos-finais", GrupoPecaRegex.Pontos, "Dois pontos seguidos (..)", "Operador de intervalo C# (..).", Rx.Pontos.DoisPontosFinais),
            Fixa("pto-tres-pontos", GrupoPecaRegex.Pontos, "Três pontos (...)", "Reticências em três pontos.", Rx.Pontos.TresPontos),
            Fixa("pto-reticencias", GrupoPecaRegex.Pontos, "Reticências Unicode (…)", "Caractere único de reticências.", Rx.Pontos.ReticenciasUnicode),
            Fixa("pto-ponto-medio", GrupoPecaRegex.Pontos, "Ponto médio (·)", "Separador ponto médio.", Rx.Pontos.PontoMedio),
            Fixa("pto-marcador", GrupoPecaRegex.Pontos, "Marcador redondo (•)", "Bullet point.", Rx.Pontos.MarcadorRedondo),

            // --- Símbolos ---
            Fixa("sim-hifen", GrupoPecaRegex.Simbolos, "Hífen (-)", "Traço simples.", Rx.Simbolos.Hifen),
            Fixa("sim-traco-medio", GrupoPecaRegex.Simbolos, "Traço médio (–)", "En-dash.", Rx.Simbolos.TracoMedio),
            Fixa("sim-travessao", GrupoPecaRegex.Simbolos, "Travessão (—)", "Em-dash.", Rx.Simbolos.Travessao),
            Fixa("sim-sublinhado", GrupoPecaRegex.Simbolos, "Sublinhado / Underline (_)", "Caractere _.", Rx.Simbolos.Sublinhado),
            Fixa("sim-mais", GrupoPecaRegex.Simbolos, "Mais (+)", "Sinal de soma literal.", Rx.Simbolos.Mais),
            Fixa("sim-asterisco", GrupoPecaRegex.Simbolos, "Asterisco (*)", "Sinal de asterisco literal.", Rx.Simbolos.Asterisco),
            Fixa("sim-igual", GrupoPecaRegex.Simbolos, "Igual (=)", "Sinal de igual.", Rx.Simbolos.Igual),
            Fixa("sim-barra", GrupoPecaRegex.Simbolos, "Barra (/)", "Barra comum.", Rx.Simbolos.Barra),
            Fixa("sim-barra-invertida", GrupoPecaRegex.Simbolos, "Barra invertida (\\)", "Backslash literal.", Rx.Simbolos.BarraInvertida),
            Fixa("sim-barra-vertical", GrupoPecaRegex.Simbolos, "Barra vertical / Pipe (|)", "Pipe literal.", Rx.Simbolos.BarraVertical),
            Fixa("sim-porcentagem", GrupoPecaRegex.Simbolos, "Porcentagem (%)", "Sinal de porcentagem.", Rx.Simbolos.Porcentagem),
            Fixa("sim-arroba", GrupoPecaRegex.Simbolos, "Arroba (@)", "Caractere @.", Rx.Simbolos.Arroba),
            Fixa("sim-hashtag", GrupoPecaRegex.Simbolos, "Hashtag / Cerquilha (#)", "Caractere #.", Rx.Simbolos.Hashtag),
            Fixa("sim-cifrao", GrupoPecaRegex.Simbolos, "Cifrão ($)", "Caractere $ literal.", Rx.Simbolos.Cifrao),
            Fixa("sim-e-comercial", GrupoPecaRegex.Simbolos, "E comercial (&)", "Caractere &.", Rx.Simbolos.EComercial),
            Fixa("sim-circunflexo", GrupoPecaRegex.Simbolos, "Circunflexo (^)", "Caractere ^ literal.", Rx.Simbolos.Circunflexo),
            Fixa("sim-til", GrupoPecaRegex.Simbolos, "Til (~)", "Caractere ~.", Rx.Simbolos.Til),
            Fixa("sim-menor-que", GrupoPecaRegex.Simbolos, "Menor que (<)", "Caractere <.", Rx.Simbolos.MenorQue),
            Fixa("sim-maior-que", GrupoPecaRegex.Simbolos, "Maior que (>)", "Caractere >.", Rx.Simbolos.MaiorQue),

            // --- Delimitadores ---
            Fixa("del-abre-parenteses", GrupoPecaRegex.Delimitadores, "Abre parênteses (", "Parêntese de abertura literal.", Rx.Delimitadores.AbreParenteses),
            Fixa("del-fecha-parenteses", GrupoPecaRegex.Delimitadores, "Fecha parênteses )", "Parêntese de fechamento literal.", Rx.Delimitadores.FechaParenteses),
            Fixa("del-abre-colchetes", GrupoPecaRegex.Delimitadores, "Abre colchetes [", "Colchete de abertura literal.", Rx.Delimitadores.AbreColchetes),
            Fixa("del-fecha-colchetes", GrupoPecaRegex.Delimitadores, "Fecha colchetes ]", "Colchete de fechamento literal.", Rx.Delimitadores.FechaColchetes),
            Fixa("del-abre-chaves", GrupoPecaRegex.Delimitadores, "Abre chaves {", "Chave de abertura literal.", Rx.Delimitadores.AbreChaves),
            Fixa("del-fecha-chaves", GrupoPecaRegex.Delimitadores, "Fecha chaves }", "Chave de fechamento literal.", Rx.Delimitadores.FechaChaves),
            Fixa("del-aspas-duplas", GrupoPecaRegex.Delimitadores, "Aspas duplas (\")", "Aspas duplas padrão.", Rx.Delimitadores.AspasDuplas),
            Fixa("del-aspas-simples", GrupoPecaRegex.Delimitadores, "Aspas simples (')", "Aspas simples padrão.", Rx.Delimitadores.AspasSimples),
            Fixa("del-crase", GrupoPecaRegex.Delimitadores, "Crase (`)", "Backtick.", Rx.Delimitadores.Crase),
            Fixa("del-aspas-duplas-abre", GrupoPecaRegex.Delimitadores, "Aspas duplas tipográficas abertura (“)", "Abre aspas curvo.", Rx.Delimitadores.AspasDuplasAbertura),
            Fixa("del-aspas-duplas-fecha", GrupoPecaRegex.Delimitadores, "Aspas duplas tipográficas fechamento (”)", "Fecha aspas curvo.", Rx.Delimitadores.AspasDuplasFechamento),
            Fixa("del-aspas-simples-abre", GrupoPecaRegex.Delimitadores, "Aspas simples tipográficas abertura (‘)", "Abre aspas simples curvo.", Rx.Delimitadores.AspasSimplesAbertura),
            Fixa("del-aspas-simples-fecha", GrupoPecaRegex.Delimitadores, "Aspas simples tipográficas fechamento (’)", "Fecha aspas simples curvo.", Rx.Delimitadores.AspasSimplesFechamento),
            Fixa("del-aspas-angulares-abre", GrupoPecaRegex.Delimitadores, "Aspas angulares abertura («)", "Guillemet de abertura.", Rx.Delimitadores.AspasAngularesAbertura),
            Fixa("del-aspas-angulares-fecha", GrupoPecaRegex.Delimitadores, "Aspas angulares fechamento (»)", "Guillemet de fechamento.", Rx.Delimitadores.AspasAngularesFechamento),

            // --- Operadores compostos ---
            Fixa("op-seta-lambda", GrupoPecaRegex.Operadores, "Seta lambda (=>)", "Operador lambda C#/JS.", Rx.Operadores.SetaLambda),
            Fixa("op-seta-ponteiro", GrupoPecaRegex.Operadores, "Seta ponteiro (->)", "Operador de seta.", Rx.Operadores.SetaPonteiro),
            Fixa("op-coalescencia", GrupoPecaRegex.Operadores, "Coalescência nula (??)", "Operador ??.", Rx.Operadores.CoalescenciaNula),
            Fixa("op-acesso-condicional", GrupoPecaRegex.Operadores, "Acesso condicional (?.)", "Operador ?. de navegação segura.", Rx.Operadores.AcessoCondicional),
            Fixa("op-igualdade", GrupoPecaRegex.Operadores, "Igualdade (==)", "Comparação de igualdade.", Rx.Operadores.Igualdade),
            Fixa("op-diferenca", GrupoPecaRegex.Operadores, "Diferença (!=)", "Comparação de diferença.", Rx.Operadores.Diferenca),
            Fixa("op-menor-igual", GrupoPecaRegex.Operadores, "Menor ou igual (<=)", "Comparação <=.", Rx.Operadores.MenorOuIgual),
            Fixa("op-maior-igual", GrupoPecaRegex.Operadores, "Maior ou igual (>=)", "Comparação >=.", Rx.Operadores.MaiorOuIgual),
            Fixa("op-e-logico", GrupoPecaRegex.Operadores, "E lógico (&&)", "Operador AND lógico.", Rx.Operadores.ELogico),
            Fixa("op-ou-logico", GrupoPecaRegex.Operadores, "OU lógico (||)", "Operador OR lógico.", Rx.Operadores.OuLogico),
            Fixa("op-incremento", GrupoPecaRegex.Operadores, "Incremento (++)", "Operador ++.", Rx.Operadores.Incremento),
            Fixa("op-decremento", GrupoPecaRegex.Operadores, "Decremento (--)", "Operador --.", Rx.Operadores.Decremento),
            Fixa("op-coment-linha", GrupoPecaRegex.Operadores, "Início de comentário de linha (//)", "Duas barras.", Rx.Operadores.ComentarioLinhaInicio),
            Fixa("op-coment-bloco-abre", GrupoPecaRegex.Operadores, "Início de comentário de bloco (/*)", "Abertura /*.", Rx.Operadores.ComentarioBlocoInicio),
            Fixa("op-coment-bloco-fecha", GrupoPecaRegex.Operadores, "Fim de comentário de bloco (*/)", "Fechamento */.", Rx.Operadores.ComentarioBlocoFim),

            // --- Posições / Âncoras ---
            Fixa("pos-inicio-linha", GrupoPecaRegex.Posicoes, "Início da linha (^)", "Ancora no começo da linha.", Rx.Posicoes.InicioLinha),
            Fixa("pos-fim-linha", GrupoPecaRegex.Posicoes, "Fim da linha ($)", "Ancora no final da linha.", Rx.Posicoes.FimLinha),
            Fixa("pos-inicio-texto", GrupoPecaRegex.Posicoes, "Início absoluto do texto (\\A)", "Apenas no começo do documento inteiro.", Rx.Posicoes.InicioTexto),
            Fixa("pos-fim-texto-antes-quebra", GrupoPecaRegex.Posicoes, "Fim do texto antes da quebra final (\\Z)", "Final do documento.", Rx.Posicoes.FimTextoAntesQuebraFinal),
            Fixa("pos-fim-texto", GrupoPecaRegex.Posicoes, "Fim absoluto do texto (\\z)", "Apenas no final absoluto do documento.", Rx.Posicoes.FimTexto),
            Fixa("pos-limite-palavra", GrupoPecaRegex.Posicoes, "Limite de palavra (\\b)", "Fronteira entre palavra e não-palavra.", Rx.Posicoes.LimitePalavra),
            Fixa("pos-fora-limite-palavra", GrupoPecaRegex.Posicoes, "Fora de limite de palavra (\\B)", "Dentro de uma palavra.", Rx.Posicoes.ForaLimitePalavra),
            Fixa("pos-proximo-match", GrupoPecaRegex.Posicoes, "Início do próximo match (\\G)", "Continuação contígua do match anterior.", Rx.Posicoes.InicioDoProximoMatch),

            // --- Padrões Prontos ---
            Fixa("pad-identificador", GrupoPecaRegex.PadroesProntos, "Identificador (nome de variável / método)", "Nome de variável, class ou método ASCII.", Rx.PadroesProntos.Identificador),
            Fixa("pad-identificador-unicode", GrupoPecaRegex.PadroesProntos, "Identificador com acentos", "Identificador que aceita acentuação.", Rx.PadroesProntos.IdentificadorUnicode),
            Fixa("pad-constante-maiuscula", GrupoPecaRegex.PadroesProntos, "CONST_MAIUSCULA (SNAKE_CASE)", "Ex.: MAX_TENTATIVAS, CHAVE_API.", Rx.PadroesProntos.ConstanteMaiuscula),
            Fixa("pad-termos-codigo-funcao", GrupoPecaRegex.PadroesProntos, "function / const / let / var", "Declarações comuns de função e variável.", Rx.Palavras("function", "const", "let", "var")),
            Fixa("pad-termos-codigo-import", GrupoPecaRegex.PadroesProntos, "import / export / from / using", "Importações e exportações de módulos.", Rx.Palavras("import", "export", "from", "using")),
            Fixa("pad-termos-codigo-fluxo", GrupoPecaRegex.PadroesProntos, "return / async / await / throw", "Fluxo de retorno e assincronicidade.", Rx.Palavras("return", "async", "await", "throw")),
            Fixa("pad-console-log", GrupoPecaRegex.PadroesProntos, "console.log / Console.WriteLine", "Chamadas comuns de log no console.", Rx.QualquerDe(Rx.Literal("console.log"), Rx.Literal("console.warn"), Rx.Literal("console.error"), Rx.Literal("Console.WriteLine"))),
            Fixa("pad-array-colchetes", GrupoPecaRegex.PadroesProntos, "array ([ ... ])", "Expressão entre colchetes na mesma linha.", new RegexPeca(@"\[[^\]\r\n]*\]")),
            Fixa("pad-numero-inteiro", GrupoPecaRegex.PadroesProntos, "Número inteiro", "Sequência de dígitos inteiros.", Rx.PadroesProntos.NumeroInteiro),
            Fixa("pad-numero-decimal", GrupoPecaRegex.PadroesProntos, "Número inteiro ou decimal", "Ex.: 42 ou 3.14.", Rx.PadroesProntos.NumeroDecimal),
            Fixa("pad-numero-sinal", GrupoPecaRegex.PadroesProntos, "Número com sinal (+ ou -)", "Ex.: -10.5, +20.", Rx.PadroesProntos.NumeroComSinal),
            Fixa("pad-numero-hex", GrupoPecaRegex.PadroesProntos, "Número hexadecimal (0x...)", "Ex.: 0xFF00AA.", Rx.PadroesProntos.NumeroHexadecimal),
            Fixa("pad-cor-hex", GrupoPecaRegex.PadroesProntos, "Cor hexadecimal (#RRGGBB)", "Ex.: #56CCF2 ou #FF56CCF2.", Rx.PadroesProntos.CorHexadecimal),
            Fixa("pad-data-iso", GrupoPecaRegex.PadroesProntos, "Data ISO (AAAA-MM-DD)", "Ex.: 2026-11-20.", Rx.PadroesProntos.DataIso),
            Fixa("pad-hora-24h", GrupoPecaRegex.PadroesProntos, "Hora 24h (HH:MM ou HH:MM:SS)", "Ex.: 08:30 ou 14:25:00.", Rx.PadroesProntos.Hora24h),
            Fixa("pad-guid", GrupoPecaRegex.PadroesProntos, "GUID / UUID", "Identificador único padrão 8-4-4-4-12.", Rx.PadroesProntos.Guid),
            Fixa("pad-url", GrupoPecaRegex.PadroesProntos, "URL (http:// ou https://)", "Endereço web completo.", Rx.PadroesProntos.UrlHttp),
            Fixa("pad-email", GrupoPecaRegex.PadroesProntos, "E-mail", "Ex.: usuario@dominio.com.", Rx.PadroesProntos.Email),
            Fixa("pad-string-duplas", GrupoPecaRegex.PadroesProntos, "string entre aspas duplas (\"...\")", "Texto entre \"...\" com suporte a escape.", Rx.PadroesProntos.StringAspasDuplas),
            Fixa("pad-string-simples", GrupoPecaRegex.PadroesProntos, "string entre aspas simples ('...')", "Texto entre '...' com suporte a escape.", Rx.PadroesProntos.StringAspasSimples),
            Fixa("pad-string-crase", GrupoPecaRegex.PadroesProntos, "Template / código entre crases (`...`)", "Código inline ou template string.", Rx.PadroesProntos.StringCrase),
            Fixa("pad-variavel-css", GrupoPecaRegex.PadroesProntos, "Variável CSS (--nome)", "Ex.: --cor-primaria.", Rx.PadroesProntos.VariavelCss),
            Fixa("pad-decorator", GrupoPecaRegex.PadroesProntos, "Decorator (@Nome)", "Ex.: @Component, @Injectable.", Rx.PadroesProntos.Decorator),
            Fixa("pad-resto-linha", GrupoPecaRegex.PadroesProntos, "Resto da linha (pode ser vazio)", "Tudo até o fim da linha atual.", Rx.PadroesProntos.RestoDaLinha),
            Fixa("pad-resto-linha-nao-vazio", GrupoPecaRegex.PadroesProntos, "Resto da linha (não vazio)", "Tudo até o fim da linha (pelo menos 1 caractere).", Rx.PadroesProntos.RestoDaLinhaNaoVazio),

            // --- Referências de grupo e expressão avançada ---
            new(
                "ref-grupo-numero",
                GrupoPecaRegex.Referencias,
                "Referência a grupo por número (\\1, \\2...)",
                "Repete exatamente o texto capturado por um grupo anterior numerado.",
                parametro =>
                {
                    if (!int.TryParse(parametro?.Trim(), out var numero) || numero < 1)
                        throw new ArgumentException("Informe um número de grupo inteiro >= 1.");
                    return Rx.ReferenciaGrupo(numero);
                },
                precisaParametro: true,
                rotuloParametro: "Número do grupo",
                exemploParametro: "1"),

            new(
                "ref-grupo-nome",
                GrupoPecaRegex.Referencias,
                "Referência a grupo por nome (\\k<nome>)",
                "Repete exatamente o texto capturado por um grupo nomeado anterior.",
                parametro => Rx.ReferenciaGrupo(parametro?.Trim() ?? string.Empty),
                precisaParametro: true,
                rotuloParametro: "Nome do grupo",
                exemploParametro: "nome")
        };

        return lista.ToArray();
    }

    private static DefinicaoPecaRegex Fixa(
        string id,
        GrupoPecaRegex grupo,
        string nomeExibicao,
        string descricao,
        RegexPeca peca) =>
        new(id, grupo, nomeExibicao, descricao, peca);

    private static RegexPeca CriarIntervalo(string? parametro, bool negar)
    {
        var texto = parametro?.Trim() ?? string.Empty;
        if (texto.Length == 3 && texto[1] == '-')
            return negar ? Rx.ExcetoIntervalo(texto[0], texto[2]) : Rx.Intervalo(texto[0], texto[2]);

        throw new ArgumentException("Informe o intervalo no formato inicio-fim, por exemplo: a-z ou 0-9.");
    }
}

