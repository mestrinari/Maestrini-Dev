namespace MaestriniDev.Services;

public sealed record NoteLanguage(string Id, string Label, string Extension, string? Highlighting, string Description, bool CanValidate);

public static class NoteLanguages
{
    public static IReadOnlyList<NoteLanguage> All { get; } = new NoteLanguage[]
    {
        new("TXT", "Texto", "txt", null, "Normaliza espaços e quebras de linha. Texto livre não tem validação sintática.", false),
        new("JSON", "JSON", "json", "JavaScript", "Valida JSON estrito e formata com Prettier. Não valida um JSON Schema.", true),
        new("JS", "JavaScript", "js", "JavaScript", "Parser Babel do Prettier. Verifica sintaxe, sem executar o código.", true),
        new("JSX", "JavaScript + JSX", "jsx", "JavaScript", "Parser Babel com JSX. Não verifica componentes, imports ou tipos.", true),
        new("TS", "TypeScript", "ts", "JavaScript", "Parser TypeScript do Prettier. Verifica sintaxe; não executa o typecheck do projeto.", true),
        new("TSX", "TypeScript + JSX", "tsx", "JavaScript", "Parser TypeScript com arquivo TSX. Sem verificação semântica de tipos.", true),
        new("CSS", "CSS", "css", "CSS", "Parser CSS do Prettier. Não verifica suporte do navegador ou regras de lint.", true),
        new("CS", "C#", "cs", "C#", "Roslyn verifica a sintaxe e formata. Não compila o projeto nem resolve referências.", true),
        new("C#LogTOJSON", "C#LogTOJSON — Log C# / JSON", "json", "C#", "Converte logs lineares de objetos e entidades C#/ORM em Object Initializers C# organizados ou em JSON estruturado (.json).", true),
        new("Markdown", "Markdown", "md", "MarkDown", "Formatação Markdown com Prettier. Não há diagnóstico de código válido/inválido para texto Markdown.", false),
        new("TXTToMarkdown", "TXTToMarkdown — Relatório Técnico (.md)", "md", "MarkDown", "Converte relatórios técnicos e documentos em TXT para Markdown (.md) organizado com títulos, metadados, tabelas alinhadas, blocos de código, indentação e seções recolhíveis.", true),
        new("TYPES.TS", "TypeScript — tipos", "types.ts", "JavaScript", "Mesmo parser TypeScript; o sufixo identifica a finalidade do arquivo.", true),
        new("SCHEMA.TS", "TypeScript — schema", "schema.ts", "JavaScript", "Mesmo parser TypeScript. Não valida o comportamento de schemas Zod, Yup ou outros.", true),
        new("STYLES.TS", "TypeScript — estilos", "styles.ts", "JavaScript", "Mesmo parser TypeScript; não é um arquivo CSS e não usa o parser CSS.", true),
        new("TEST.TS", "TypeScript — testes", "test.ts", "JavaScript", "Mesmo parser TypeScript. Formatar ou validar não executa testes.", true),
        new("SPEC.TS", "TypeScript — especificações", "spec.ts", "JavaScript", "Mesmo parser TypeScript. Formatar ou validar não executa testes.", true),
        new("CONFIG.TS", "TypeScript — configuração", "config.ts", "JavaScript", "Mesmo parser TypeScript; não carrega nem executa a configuração.", true),
        new("D.TS", "TypeScript — declarações", "d.ts", "JavaScript", "Parser TypeScript com extensão .d.ts. Não verifica compatibilidade com o projeto.", true)
    };

    public static NoteLanguage Get(string id)
    {
        var canonical = id.Trim().ToUpperInvariant() switch
        {
            "C#" or ".CS" => "CS",
            "C#LOGTOJSON" or "CSLOGTOJSON" or ".C#LOGTOJSON" => "C#LogTOJSON",
            "TXTTOMARKDOWN" or "TXT2MD" or "TXTTOMD" or ".TXTTOMARKDOWN" => "TXTToMarkdown",
            "MD" or ".MD" or "MARKDOWN" => "Markdown",
            _ => id
        };
        return All.FirstOrDefault(item => item.Id.Equals(canonical, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }

    public static NoteLanguage FromPath(string? path) => path == null ? All[0] :
        All.OrderByDescending(item => item.Extension.Length)
            .FirstOrDefault(item => path.EndsWith("." + item.Extension, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
