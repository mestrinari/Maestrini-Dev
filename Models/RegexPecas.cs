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
    }

    public static class Posicoes
    {
        public static readonly RegexPeca InicioLinha = new("^");
        public static readonly RegexPeca FimLinha = new("$");
        public static readonly RegexPeca InicioTexto = new(@"\A");
        public static readonly RegexPeca FimTexto = new(@"\z");
        public static readonly RegexPeca LimitePalavra = new(@"\b");
        public static readonly RegexPeca ForaLimitePalavra = new(@"\B");
        public static readonly RegexPeca InicioDoProximoMatch = new(@"\G");
    }
}
