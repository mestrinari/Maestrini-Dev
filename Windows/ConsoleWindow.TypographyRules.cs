using System;
using System.Text.RegularExpressions;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private enum TypographyRegion
    {
        Any,
        Comment,
        String,
        Code
    }

    private sealed class TypographyRule
    {
        public string Category { get; }
        public string[] Languages { get; }
        public int Priority { get; }
        public TypographyRegion Region { get; }
        public string? CaptureGroup { get; }
        public Regex Expression { get; }

        public TypographyRule(
            string category,
            string pattern,
            string[] languages,
            int priority = 50,
            TypographyRegion region = TypographyRegion.Any,
            string? captureGroup = null,
            RegexOptions options = RegexOptions.None)
        {
            Category = category;
            Languages = languages;
            Priority = priority;
            Region = region;
            CaptureGroup = captureGroup;
            Expression = new Regex(
                pattern,
                options | RegexOptions.Compiled | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)
            );
        }
    }

    private static readonly string[] CodeRuleLanguages =
    [
        "CS", "C#", ".cs", "C#LogTOJSON", "JS", "JSX", "TS", "TSX",
        "TYPES.TS", "SCHEMA.TS", "STYLES.TS", "TEST.TS", "SPEC.TS",
        "CONFIG.TS", "D.TS", "JSON", "CSS"
    ];

    private static readonly string[] CSharpRuleLanguages = ["CS", "C#", ".cs", "C#LogTOJSON"];
    private static readonly string[] JavaScriptRuleLanguages =
    [
        "JS", "JSX", "TS", "TSX", "TYPES.TS", "SCHEMA.TS", "STYLES.TS",
        "TEST.TS", "SPEC.TS", "CONFIG.TS", "D.TS"
    ];

    private static readonly string[] MarkdownRuleLanguages = ["Markdown", "TXTToMarkdown", ".md"];
    private static readonly string[] TaskRuleLanguages = [.. CodeRuleLanguages, .. MarkdownRuleLanguages];

    private static readonly TypographyRule[] TaskTypographyRules =
    [
        new(
            "Marcadores TODO",
            @"\b(?:TODO|FIXME|HACK)\b",
            CodeRuleLanguages,
            priority: 100,
            region: TypographyRegion.Comment,
            options: RegexOptions.IgnoreCase
        ),
        new(
            "Avisos em comentários",
            @"\b(?:NOTE|WARN|IMPORTANT|BUG|REVIEW)\b",
            CodeRuleLanguages,
            priority: 105,
            region: TypographyRegion.Comment,
            options: RegexOptions.IgnoreCase
        ),
        new(
            "Lista Tarefas",
            @"^[ \t]*-[ \t]+[^\r\n]*?\.",
            TaskRuleLanguages,
            priority: 30
        ),
        new(
            "Datas ISO",
            @"\b\d{4}-\d{2}-\d{2}\b",
            TaskRuleLanguages,
            priority: 90
        )
    ];

    private static readonly TypographyRule[] MarkdownTypographyRules =
    [
        new(
            "Titulo Tarefas",
            @"^[ \t]+[^\r\n]*?[,:;](?=[ \t]|$)",
            MarkdownRuleLanguages,
            priority: 40
        ),
        new(
            "Checklist Markdown",
            @"^[ \t]*[-*][ \t]+\[(?:[ xX])\]",
            MarkdownRuleLanguages,
            priority: 55
        ),
        new(
            "Citações Markdown",
            @"^[ \t]*>[ \t]*[^\r\n]*",
            MarkdownRuleLanguages,
            priority: 45
        ),
        new(
            "Negrito Markdown",
            @"\*\*(?<conteudo>[^*\r\n]+)\*\*",
            MarkdownRuleLanguages,
            priority: 60,
            captureGroup: "conteudo"
        ),
        new(
            "Texto de links Markdown",
            @"\[(?<titulo>[^\]\r\n]+)\]\([^\)\r\n]*\)",
            MarkdownRuleLanguages,
            priority: 65,
            captureGroup: "titulo"
        )
    ];

    private static readonly TypographyRule[] CSharpTypographyRules =
    [
        new(
            "Diretivas C#",
            @"^[ \t]*#(?:if|elif|else|endif|region|endregion|nullable|pragma|define|undef)\b[^\r\n]*",
            CSharpRuleLanguages,
            priority: 60,
            region: TypographyRegion.Code
        ),
        new(
            "Declarações de tipos C#",
            @"\b(?:class|interface|record|struct|enum)\s+(?<nome>[A-Za-z_]\w*)",
            CSharpRuleLanguages,
            priority: 65,
            region: TypographyRegion.Code,
            captureGroup: "nome"
        ),
        new(
            "Atributos C#",
            @"\[(?:Required|Key|Obsolete|HttpGet|HttpPost|Authorize)\b[^\]\r\n]*\]",
            CSharpRuleLanguages,
            priority: 75,
            region: TypographyRegion.Code
        )
    ];

    private static readonly TypographyRule[] JavaScriptTypographyRules =
    [
        new(
            "Decorators TypeScript",
            @"@[A-Za-z_]\w*",
            JavaScriptRuleLanguages,
            priority: 70,
            region: TypographyRegion.Code
        ),
        new(
            "Declarações de funções JS",
            @"\bfunction\s+(?<nome>[A-Za-z_$][\w$]*)",
            JavaScriptRuleLanguages,
            priority: 65,
            region: TypographyRegion.Code,
            captureGroup: "nome"
        )
    ];

    private static readonly TypographyRule[] CodeTypographyRules =
    [
        new(
            "Constantes maiúsculas",
            @"\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+\b",
            CodeRuleLanguages,
            priority: 80,
            region: TypographyRegion.Code
        )
    ];

    private static readonly TypographyRule[] DataTypographyRules =
    [
        new(
            "Propriedades JSON",
            @"(?<chave>""(?:\\.|[^""\\])*"")(?=\s*:)",
            ["JSON"],
            priority: 85,
            captureGroup: "chave"
        ),
        new(
            "Variáveis CSS",
            @"--[A-Za-z_][\w-]*",
            ["CSS"],
            priority: 80,
            region: TypographyRegion.Code
        )
    ];

    private static readonly TypographyRule[] ManualTypographyRules =
    [
        .. TaskTypographyRules,
        .. MarkdownTypographyRules,
        .. CSharpTypographyRules,
        .. JavaScriptTypographyRules,
        .. CodeTypographyRules,
        .. DataTypographyRules,
    ];
}
