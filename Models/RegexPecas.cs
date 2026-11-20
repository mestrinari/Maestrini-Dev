using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace MaestriniDev.Windows;

public readonly record struct RegexPeca(string Padrao)
{
    public static RegexPeca operator +(RegexPeca esquerda, RegexPeca direita) =>
        new(esquerda.Padrao + direita.Padrao);

    public static RegexPeca operator |(RegexPeca esquerda, RegexPeca direita) =>
        new($"(?:{esquerda.Padrao}|{direita.Padrao})");

    public RegexPeca Grupo() => new($"(?:{Padrao})");

    public RegexPeca Captura() => new($"({Padrao})");

    public RegexPeca Captura(string nome)
    {
        if (string.IsNullOrWhiteSpace(nome) ||
            !Regex.IsMatch(nome, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new ArgumentException("Nome de grupo inválido.", nameof(nome));

        return new($"(?<{nome}>{Padrao})");
    }

    public RegexPeca Opcional(bool guloso = true) => Quantificar("?", guloso);

    public RegexPeca ZeroOuMais(bool guloso = true) => Quantificar("*", guloso);

    public RegexPeca UmOuMais(bool guloso = true) => Quantificar("+", guloso);

    public RegexPeca Exatamente(int quantidade)
    {
        if (quantidade < 0) throw new ArgumentOutOfRangeException(nameof(quantidade));
        return Quantificar($"{{{quantidade}}}", true);
    }

    public RegexPeca Entre(int minimo, int maximo, bool guloso = true)
    {
        if (minimo < 0 || maximo < minimo)
            throw new ArgumentOutOfRangeException(nameof(maximo));

        return Quantificar($"{{{minimo},{maximo}}}", guloso);
    }

    public RegexPeca NoMinimo(int minimo, bool guloso = true)
    {
        if (minimo < 0) throw new ArgumentOutOfRangeException(nameof(minimo));
        return Quantificar($"{{{minimo},}}", guloso);
    }

    public RegexPeca NoMaximo(int maximo, bool guloso = true)
    {
        if (maximo < 0) throw new ArgumentOutOfRangeException(nameof(maximo));
        return Quantificar($"{{0,{maximo}}}", guloso);
    }

    public RegexPeca ExigirAFrente() => new($"(?={Padrao})");

    public RegexPeca ProibirAFrente() => new($"(?!{Padrao})");

    public RegexPeca ExigirAtras() => new($"(?<={Padrao})");

    public RegexPeca ProibirAtras() => new($"(?<!{Padrao})");

    public RegexPeca GrupoAtomico() => new($"(?>{Padrao})");

    public RegexPeca IgnorandoMaiusculas() => new($"(?i:{Padrao})");

    public RegexPeca DiferenciandoMaiusculas() => new($"(?-i:{Padrao})");

    public RegexPeca EntreDelimitadores(RegexPeca abertura, RegexPeca fechamento) =>
        abertura + this + fechamento;

    public Regex CriarRegex(
        RegexOptions opcoes = RegexOptions.None,
        TimeSpan? tempoLimite = null) =>
        new(Padrao, opcoes, tempoLimite ?? TimeSpan.FromSeconds(1));

    public override string ToString() => Padrao;

    private RegexPeca Quantificar(string quantificador, bool guloso) =>
        new($"(?:{Padrao}){quantificador}{(guloso ? "" : "?")}");
}

public static class Rx
{
    public static RegexPeca Literal(string texto) => new(Regex.Escape(texto));

    public static RegexPeca Padrao(string expressao) => new(expressao);

    public static RegexPeca Sequencia(params RegexPeca[] pecas)
    {
        ArgumentNullException.ThrowIfNull(pecas);
        return new(string.Concat(pecas.Select(p => p.Padrao)));
    }

    public static RegexPeca QualquerDe(params RegexPeca[] opcoes)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        if (opcoes.Length == 0)
            throw new ArgumentException("Informe ao menos uma opção.", nameof(opcoes));
        if (opcoes.Length == 1)
            return opcoes[0];

        return new($"(?:{string.Join("|", opcoes.Select(o => o.Padrao))})");
    }

    public static RegexPeca Palavras(params string[] palavras)
    {
        ArgumentNullException.ThrowIfNull(palavras);
        var validas = palavras
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Regex.Escape(p.Trim()))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (validas.Length == 0)
            throw new ArgumentException("Informe ao menos uma palavra.", nameof(palavras));

        return new($@"\b(?:{string.Join("|", validas)})\b");
    }

    public static RegexPeca Intervalo(char inicio, char fim)
    {
        if (fim < inicio)
            throw new ArgumentOutOfRangeException(nameof(fim), "O caractere final deve ser maior ou igual ao inicial.");

        return new($"[{EscaparClasse(inicio)}-{EscaparClasse(fim)}]");
    }

    public static RegexPeca ExcetoIntervalo(char inicio, char fim)
    {
        if (fim < inicio)
            throw new ArgumentOutOfRangeException(nameof(fim), "O caractere final deve ser maior ou igual ao inicial.");

        return new($"[^{EscaparClasse(inicio)}-{EscaparClasse(fim)}]");
    }

    public static RegexPeca ReferenciaGrupo(int numero)
    {
        if (numero < 1)
            throw new ArgumentOutOfRangeException(nameof(numero), "O número do grupo deve ser >= 1.");

        return new($@"\{numero}");
    }

    public static RegexPeca ReferenciaGrupo(string nome)
    {
        if (string.IsNullOrWhiteSpace(nome) || !Regex.IsMatch(nome, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new ArgumentException("Nome de grupo inválido.", nameof(nome));

        return new($@"\k<{nome}>");
    }

    public static RegexPeca Classe(params char[] caracteres) => MontarClasse(false, caracteres);

    public static RegexPeca Exceto(params char[] caracteres) => MontarClasse(true, caracteres);

    private static RegexPeca MontarClasse(bool negar, char[] caracteres)
    {
        ArgumentNullException.ThrowIfNull(caracteres);
        if (caracteres.Length == 0)
            throw new ArgumentException("A classe precisa ter ao menos um caractere.", nameof(caracteres));

        var conteudo = string.Concat(caracteres.Select(EscaparClasse));
        return new($"[{(negar ? "^" : "")}{conteudo}]");
    }

    private static string EscaparClasse(char caractere) => caractere switch
    {
        '\\' => @"\\",
        '-' => @"\-",
        '^' => @"\^",
        '[' => @"\[",
        ']' => @"\]",
        '\n' => @"\n",
        '\r' => @"\r",
        '\t' => @"\t",
        '\f' => @"\f",
        '\v' => @"\v",
        _ => caractere.ToString()
    };

    public static class Caracteres
    {
        public static readonly RegexPeca QualquerExcetoLF = new(@".");
        public static readonly RegexPeca QualquerIncluindoQuebras = new(@"[\s\S]");
        public static readonly RegexPeca QualquerExcetoCRLF = new(@"[^\r\n]");
        public static readonly RegexPeca LetraUnicode = new(@"\p{L}");
        public static readonly RegexPeca LetraMaiusculaUnicode = new(@"\p{Lu}");
        public static readonly RegexPeca LetraMinusculaUnicode = new(@"\p{Ll}");
        public static readonly RegexPeca LetraAscii = new(@"[A-Za-z]");
        public static readonly RegexPeca LetraMaiusculaAscii = new(@"[A-Z]");
        public static readonly RegexPeca LetraMinusculaAscii = new(@"[a-z]");
        public static readonly RegexPeca Digito = new(@"\d");
        public static readonly RegexPeca NaoDigito = new(@"\D");
        public static readonly RegexPeca DigitoAscii = new(@"[0-9]");
        public static readonly RegexPeca LetraOuDigitoAscii = new(@"[A-Za-z0-9]");
        public static readonly RegexPeca Hexadecimal = new(@"[0-9A-Fa-f]");
        public static readonly RegexPeca Binario = new(@"[01]");
        public static readonly RegexPeca Octal = new(@"[0-7]");
        public static readonly RegexPeca LetraOuSublinhadoAscii = new(@"[A-Za-z_]");
        public static readonly RegexPeca CaractereIdentificadorAscii = new(@"[A-Za-z0-9_]");
        public static readonly RegexPeca NaoLetraAscii = new(@"[^A-Za-z]");
        public static readonly RegexPeca AsciiImprimivel = new(@"[\x20-\x7E]");
        public static readonly RegexPeca CaractereNulo = new(@"\0");
        public static readonly RegexPeca Palavra = new(@"\w");
        public static readonly RegexPeca NaoPalavra = new(@"\W");
        public static readonly RegexPeca MarcaUnicode = new(@"\p{M}");
        public static readonly RegexPeca SimboloUnicode = new(@"\p{S}");
        public static readonly RegexPeca PontuacaoUnicode = new(@"\p{P}");
        public static readonly RegexPeca ControleUnicode = new(@"\p{Cc}");
    }

    public static class Espacos
    {
        public static readonly RegexPeca Simples = new(" ");
        public static readonly RegexPeca Tabulacao = new(@"\t");
        public static readonly RegexPeca HorizontalAscii = new(@"[ \t]");
        public static readonly RegexPeca Branco = new(@"\s");
        public static readonly RegexPeca NaoBranco = new(@"\S");
        public static readonly RegexPeca BrancoSemQuebra = new(@"[^\S\r\n\u0085\u2028\u2029]");
        public static readonly RegexPeca QuebraLF = new(@"\n");
        public static readonly RegexPeca RetornoCR = new(@"\r");
        public static readonly RegexPeca QuebraCRLF = new(@"\r\n");
        public static readonly RegexPeca QuebraQualquer = new(@"(?:\r\n|[\r\n\u0085\u2028\u2029])");
        public static readonly RegexPeca TabulacaoVertical = new(@"\v");
        public static readonly RegexPeca AvancoPagina = new(@"\f");
    }

    public static class Pontos
    {
        public static readonly RegexPeca PontoFinal = new(@"\.");
        public static readonly RegexPeca DoisPontos = new(":");
        public static readonly RegexPeca PontoEVirgula = new(";");
        public static readonly RegexPeca Virgula = new(",");
        public static readonly RegexPeca Interrogacao = new(@"\?");
        public static readonly RegexPeca Exclamacao = new("!");
        public static readonly RegexPeca DoisPontosFinais = new(@"\.{2}");
        public static readonly RegexPeca TresPontos = new(@"\.{3}");
        public static readonly RegexPeca ReticenciasUnicode = new("…");
        public static readonly RegexPeca PontoMedio = new("·");
        public static readonly RegexPeca MarcadorRedondo = new("•");
    }

    public static class Simbolos
    {
        public static readonly RegexPeca Hifen = new("-");
        public static readonly RegexPeca TracoMedio = new("–");
        public static readonly RegexPeca Travessao = new("—");
        public static readonly RegexPeca Sublinhado = new("_");
        public static readonly RegexPeca Mais = new(@"\+");
        public static readonly RegexPeca Asterisco = new(@"\*");
        public static readonly RegexPeca Igual = new("=");
        public static readonly RegexPeca Barra = new("/");
        public static readonly RegexPeca BarraInvertida = new(@"\\");
        public static readonly RegexPeca BarraVertical = new(@"\|");
        public static readonly RegexPeca Porcentagem = new("%");
        public static readonly RegexPeca Arroba = new("@");
        public static readonly RegexPeca Hashtag = new(@"\#");
        public static readonly RegexPeca Cifrao = new(@"\$");
        public static readonly RegexPeca EComercial = new("&");
        public static readonly RegexPeca Circunflexo = new(@"\^");
        public static readonly RegexPeca Til = new("~");
        public static readonly RegexPeca MenorQue = new("<");
        public static readonly RegexPeca MaiorQue = new(">");
    }

    public static class Delimitadores
    {
        public static readonly RegexPeca AbreParenteses = new(@"\(");
        public static readonly RegexPeca FechaParenteses = new(@"\)");
        public static readonly RegexPeca AbreColchetes = new(@"\[");
        public static readonly RegexPeca FechaColchetes = new(@"\]");
        public static readonly RegexPeca AbreChaves = new(@"\{");
        public static readonly RegexPeca FechaChaves = new(@"\}");
        public static readonly RegexPeca AspasDuplas = new("\"");
        public static readonly RegexPeca AspasSimples = new("'");
        public static readonly RegexPeca Crase = new("`");
        public static readonly RegexPeca AspasDuplasAbertura = new("“");
        public static readonly RegexPeca AspasDuplasFechamento = new("”");
        public static readonly RegexPeca AspasSimplesAbertura = new("‘");
        public static readonly RegexPeca AspasSimplesFechamento = new("’");
        public static readonly RegexPeca AspasAngularesAbertura = new("«");
        public static readonly RegexPeca AspasAngularesFechamento = new("»");
    }

    public static class Operadores
    {
        public static readonly RegexPeca SetaLambda = new("=>");
        public static readonly RegexPeca SetaPonteiro = new("->");
        public static readonly RegexPeca CoalescenciaNula = new(@"\?\?");
        public static readonly RegexPeca AcessoCondicional = new(@"\?\.");
        public static readonly RegexPeca Igualdade = new("==");
        public static readonly RegexPeca Diferenca = new("!=");
        public static readonly RegexPeca MenorOuIgual = new("<=");
        public static readonly RegexPeca MaiorOuIgual = new(">=");
        public static readonly RegexPeca ELogico = new("&&");
        public static readonly RegexPeca OuLogico = new(@"\|\|");
        public static readonly RegexPeca Incremento = new(@"\+\+");
        public static readonly RegexPeca Decremento = new("--");
        public static readonly RegexPeca ComentarioLinhaInicio = new("//");
        public static readonly RegexPeca ComentarioBlocoInicio = new(@"/\*");
        public static readonly RegexPeca ComentarioBlocoFim = new(@"\*/");
    }

    public static class Posicoes
    {
        public static readonly RegexPeca InicioLinha = new("^");
        public static readonly RegexPeca FimLinha = new("$");
        public static readonly RegexPeca InicioTexto = new(@"\A");
        public static readonly RegexPeca FimTextoAntesQuebraFinal = new(@"\Z");
        public static readonly RegexPeca FimTexto = new(@"\z");
        public static readonly RegexPeca LimitePalavra = new(@"\b");
        public static readonly RegexPeca ForaLimitePalavra = new(@"\B");
        public static readonly RegexPeca InicioDoProximoMatch = new(@"\G");
    }

    public static class PadroesProntos
    {
        public static readonly RegexPeca Identificador = new(@"[A-Za-z_][A-Za-z0-9_]*");
        public static readonly RegexPeca IdentificadorUnicode = new(@"[\p{L}_][\p{L}\p{N}_]*");
        public static readonly RegexPeca ConstanteMaiuscula = new(@"\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+\b");
        public static readonly RegexPeca NumeroInteiro = new(@"\b\d+\b");
        public static readonly RegexPeca NumeroDecimal = new(@"\b\d+(?:\.\d+)?\b");
        public static readonly RegexPeca NumeroComSinal = new(@"[+-]?\d+(?:\.\d+)?");
        public static readonly RegexPeca NumeroHexadecimal = new(@"\b0[xX][0-9A-Fa-f]+\b");
        public static readonly RegexPeca CorHexadecimal = new(@"#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\b");
        public static readonly RegexPeca DataIso = new(@"\b\d{4}-\d{2}-\d{2}\b");
        public static readonly RegexPeca Hora24h = new(@"\b\d{2}:\d{2}(?::\d{2})?\b");
        public static readonly RegexPeca Guid = new(@"\b[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\b");
        public static readonly RegexPeca UrlHttp = new(@"https?://[^\s""'<>]+");
        public static readonly RegexPeca Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}");
        public static readonly RegexPeca StringAspasDuplas = new(@"""(?:\\.|[^""\\])*""");
        public static readonly RegexPeca StringAspasSimples = new(@"'(?:\\.|[^'\\])*'");
        public static readonly RegexPeca StringCrase = new(@"`(?:\\.|[^`\\])*`");
        public static readonly RegexPeca VariavelCss = new(@"--[A-Za-z_][\w-]*");
        public static readonly RegexPeca Decorator = new(@"@[A-Za-z_]\w*");
        public static readonly RegexPeca RestoDaLinha = new(@"[^\r\n]*");
        public static readonly RegexPeca RestoDaLinhaNaoVazio = new(@"[^\r\n]+");
    }
}
