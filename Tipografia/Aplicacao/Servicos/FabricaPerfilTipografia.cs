using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Aplicacao.Servicos;

/// <summary>
/// Fábrica de perfis de tipografia.
/// Permite começar completamente do zero, partir de uma base mínima, ou aproveitar
/// todos os padrões sintáticos que o Roslyn oferece (granular ou agrupado).
/// </summary>
public static class FabricaPerfilTipografia
{
    /// <summary>
    /// Cria um perfil 100% vazio — nenhuma categoria, nenhum mapeamento e nenhuma regra manual.
    /// Ideal para construir sua própria tipagem do zero.
    /// </summary>
    public static PerfilTipografia CriarDoZero(
        string nome = "Meu Perfil do Zero",
        string descricao = "Perfil totalmente vazio para configuração manual.",
        bool usarAnaliseRoslyn = true)
    {
        return PerfilTipografia.CriarVazio(nome, descricao, usarAnaliseRoslyn);
    }

    /// <summary>
    /// Cria um perfil enxuto contendo apenas a categoria base 'texto-comum',
    /// pronto para você adicionar manualmente suas categorias e regras.
    /// </summary>
    public static PerfilTipografia CriarBaseMinima(
        string nome = "Perfil Base",
        string descricao = "Contém apenas o estilo base do documento.")
    {
        var perfil = PerfilTipografia.CriarVazio(nome, descricao, usarAnaliseRoslyn: true);
        perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
            PerfilTipografia.IdCategoriaTextoComum,
            "Texto comum",
            GrupoCategoria.Base,
            EstiloTipografico.Vazio,
            "Estilo padrão aplicado ao documento antes das demais categorias.",
            prioridade: 0,
            origem: OrigemClassificacao.Base));

        return perfil;
    }

    /// <summary>
    /// Cria um perfil completo aproveitando TODOS os elementos sintáticos que o Roslyn
    /// identifica em C# de forma granular (1 categoria por elemento sintático),
    /// permitindo personalizar cada detalhe separadamente e ainda adicionar regras manuais.
    /// </summary>
    public static PerfilTipografia CriarPadraoRoslynCompleto(
        string nome = "Padrão Roslyn Completo",
        bool incluirExemplosRegrasManuais = true)
    {
        var perfil = CriarBaseMinima(
            nome,
            "Aproveita todos os elementos sintáticos granulares expostos pelo Roslyn para C#.");

        void Registrar(
            ElementoSintaticoCSharp elemento,
            string id,
            string nomeExibicao,
            GrupoCategoria grupo,
            string descricao,
            int prioridade = 10)
        {
            perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                id,
                nomeExibicao,
                grupo,
                EstiloTipografico.Vazio,
                descricao,
                prioridade,
                ativa: true,
                origem: OrigemClassificacao.RoslynSintatico));

            perfil.MapearElementoRoslyn(elemento, id);
        }

        // Palavras-chave
        Registrar(ElementoSintaticoCSharp.PalavraChave, "palavra-chave", "Palavras-chave", GrupoCategoria.PalavrasChave, "Modificadores e palavras reservadas gerais (public, class, static, new, using...).");
        Registrar(ElementoSintaticoCSharp.PalavraChaveControleFluxo, "controle-fluxo", "Controle de fluxo", GrupoCategoria.PalavrasChave, "if, else, switch, for, foreach, while, return, try, catch, await, throw...");
        Registrar(ElementoSintaticoCSharp.PalavraChaveContextual, "palavra-chave-contextual", "Palavras-chave contextuais", GrupoCategoria.PalavrasChave, "var, async, partial, record, init, where, select, nameof, with...");
        Registrar(ElementoSintaticoCSharp.TipoPrimitivo, "tipo-primitivo", "Tipos primitivos", GrupoCategoria.PalavrasChave, "int, string, bool, double, decimal, void, object, char...");
        Registrar(ElementoSintaticoCSharp.LiteralBooleanoOuNulo, "booleano-nulo", "Booleanos e nulos", GrupoCategoria.PalavrasChave, "true, false, null, default.");

        // Declarações e referências de tipos
        Registrar(ElementoSintaticoCSharp.DeclaracaoNamespace, "declaracao-namespace", "Namespaces", GrupoCategoria.TiposEDeclaracoes, "Nomes declarados em instruções namespace.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoClasse, "declaracao-classe", "Declarações de classe", GrupoCategoria.TiposEDeclaracoes, "Nome de classes em declarações class.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoInterface, "declaracao-interface", "Declarações de interface", GrupoCategoria.TiposEDeclaracoes, "Nome de interfaces em declarações interface.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoStruct, "declaracao-struct", "Declarações de struct", GrupoCategoria.TiposEDeclaracoes, "Nome de structs em declarações struct.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoRecord, "declaracao-record", "Declarações de record", GrupoCategoria.TiposEDeclaracoes, "Nome de records em declarações record.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoEnum, "declaracao-enum", "Declarações de enum", GrupoCategoria.TiposEDeclaracoes, "Nome de enums em declarações enum.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoDelegate, "declaracao-delegate", "Declarações de delegate", GrupoCategoria.TiposEDeclaracoes, "Nome de delegates em declarações delegate.");
        Registrar(ElementoSintaticoCSharp.ParametroTipoGenerico, "parametro-generico", "Parâmetros genéricos", GrupoCategoria.TiposEDeclaracoes, "Parâmetros de tipo como T, TChave, TValor.");
        Registrar(ElementoSintaticoCSharp.ReferenciaTipo, "referencia-tipo", "Referências de tipos", GrupoCategoria.TiposEDeclaracoes, "Uso de tipos em variáveis, retornos, herança, casts e new Tipo().");

        // Membros e variáveis
        Registrar(ElementoSintaticoCSharp.DeclaracaoMetodo, "declaracao-metodo", "Declarações de método", GrupoCategoria.MembrosEVariaveis, "Nome de métodos declarados.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoConstrutor, "declaracao-construtor", "Construtores", GrupoCategoria.MembrosEVariaveis, "Nome de construtores.");
        Registrar(ElementoSintaticoCSharp.InvocacaoMetodo, "invocacao-metodo", "Invocações de método", GrupoCategoria.MembrosEVariaveis, "Chamadas de métodos e funções.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoPropriedade, "declaracao-propriedade", "Declarações de propriedade", GrupoCategoria.MembrosEVariaveis, "Nome de propriedades declaradas.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoCampo, "declaracao-campo", "Declarações de campo", GrupoCategoria.MembrosEVariaveis, "Nome de campos/constantes de classe.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoEvento, "declaracao-evento", "Declarações de evento", GrupoCategoria.MembrosEVariaveis, "Nome de eventos declarados.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoMembroEnum, "membro-enum", "Membros de enum", GrupoCategoria.MembrosEVariaveis, "Itens declarados dentro de um enum.");
        Registrar(ElementoSintaticoCSharp.AcessoMembro, "acesso-membro", "Acesso a membros", GrupoCategoria.MembrosEVariaveis, "Propriedades ou campos acessados após ponto (objeto.Membro).");
        Registrar(ElementoSintaticoCSharp.DeclaracaoParametro, "parametro", "Parâmetros", GrupoCategoria.MembrosEVariaveis, "Parâmetros de métodos, construtores e lambdas.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoVariavelLocal, "variavel-local", "Variáveis locais", GrupoCategoria.MembrosEVariaveis, "Variáveis declaradas dentro de métodos e blocos.");
        Registrar(ElementoSintaticoCSharp.IdentificadorComum, "identificador-comum", "Identificadores comuns", GrupoCategoria.MembrosEVariaveis, "Demais identificadores no código.", prioridade: 5);

        // Atributos e pré-processador
        Registrar(ElementoSintaticoCSharp.Atributo, "atributo-csharp", "Atributos C#", GrupoCategoria.AtributosEDiretivas, "Atributos entre colchetes como [Obsolete], [HttpGet], [Required].");
        Registrar(ElementoSintaticoCSharp.DiretivaPreprocessador, "diretiva-preprocessador", "Diretivas de pré-processador", GrupoCategoria.AtributosEDiretivas, "Diretivas #if, #region, #nullable, #pragma, etc.");
        Registrar(ElementoSintaticoCSharp.CodigoDesativadoPreprocessador, "codigo-desativado", "Código desativado (#if)", GrupoCategoria.AtributosEDiretivas, "Trechos inativos por diretivas condicionais de compilação.");

        // Literais
        Registrar(ElementoSintaticoCSharp.StringLiteral, "string-literal", "Strings", GrupoCategoria.Literais, "Strings normais, verbatim (@\"...\") e raw (\"\"\"...\"\"\").");
        Registrar(ElementoSintaticoCSharp.StringInterpolada, "string-interpolada", "Strings interpoladas", GrupoCategoria.Literais, "Partes textuais e delimitadores de strings interpoladas ($\"...\").");
        Registrar(ElementoSintaticoCSharp.CaractereLiteral, "caractere-literal", "Caracteres", GrupoCategoria.Literais, "Literais de caractere ('a').");
        Registrar(ElementoSintaticoCSharp.NumeroLiteral, "numero-literal", "Números", GrupoCategoria.Literais, "Literais numéricos inteiros, decimais, hexadecimais e binários.");

        // Comentários
        Registrar(ElementoSintaticoCSharp.ComentarioLinha, "comentario-linha", "Comentários de linha", GrupoCategoria.Comentarios, "Comentários iniciados por //.");
        Registrar(ElementoSintaticoCSharp.ComentarioBloco, "comentario-bloco", "Comentários de bloco", GrupoCategoria.Comentarios, "Comentários multilinha /* ... */.");
        Registrar(ElementoSintaticoCSharp.ComentarioDocumentacaoXml, "comentario-xml", "Comentários de documentação XML", GrupoCategoria.Comentarios, "Comentários /// e /** ... */.");

        // Operadores e pontuação
        Registrar(ElementoSintaticoCSharp.Operador, "operador", "Operadores", GrupoCategoria.OperadoresEPontuacao, "Operadores aritméticos, lógicos, relacionais, lambda (=>) e atribuição.");
        Registrar(ElementoSintaticoCSharp.Pontuacao, "pontuacao", "Pontuação e delimitadores", GrupoCategoria.OperadoresEPontuacao, "Chaves, parênteses, colchetes, ponto e vírgula, vírgulas.");

        if (incluirExemplosRegrasManuais)
        {
            perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                "marcador-todo",
                "Marcadores TODO / FIXME / HACK",
                GrupoCategoria.RegraManual,
                EstiloTipografico.Vazio,
                "Destaca marcadores de tarefa exclusivamente dentro de comentários reais.",
                prioridade: 100,
                ativa: true,
                origem: OrigemClassificacao.RegraManual));

            perfil.AdicionarOuAtualizarRegraManual(new RegraManualTipografia(
                id: "regra-marcadores-todo",
                categoriaId: "marcador-todo",
                padraoRegex: @"\b(?:TODO|FIXME|HACK)\b",
                linguagens: ["CS", "C#", ".cs", "C#LogTOJSON"],
                regiao: RegiaoCodigo.Comentario,
                prioridade: 100,
                ignorarMaiusculas: true));
        }

        return perfil;
    }

    /// <summary>
    /// Cria um perfil enxuto com categorias agrupadas (menos itens para configurar),
    /// ainda utilizando toda a precisão sintática do Roslyn por baixo dos panos.
    /// </summary>
    public static PerfilTipografia CriarPadraoRoslynAgrupado(string nome = "Padrão Roslyn Agrupado")
    {
        var perfil = CriarBaseMinima(
            nome,
            "Agrupa os elementos sintáticos do Roslyn em categorias essenciais.");

        void RegistrarGrupo(string id, string nomeExibicao, GrupoCategoria grupo, ElementoSintaticoCSharp[] elementos)
        {
            perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                id,
                nomeExibicao,
                grupo,
                EstiloTipografico.Vazio,
                string.Empty,
                prioridade: 10,
                ativa: true,
                origem: OrigemClassificacao.RoslynSintatico));

            foreach (var elemento in elementos)
                perfil.MapearElementoRoslyn(elemento, id);
        }

        RegistrarGrupo("palavras-chave", "Palavras-chave", GrupoCategoria.PalavrasChave,
        [
            ElementoSintaticoCSharp.PalavraChave,
            ElementoSintaticoCSharp.PalavraChaveControleFluxo,
            ElementoSintaticoCSharp.PalavraChaveContextual,
            ElementoSintaticoCSharp.TipoPrimitivo,
            ElementoSintaticoCSharp.LiteralBooleanoOuNulo
        ]);

        RegistrarGrupo("tipos-classes", "Tipos e classes", GrupoCategoria.TiposEDeclaracoes,
        [
            ElementoSintaticoCSharp.DeclaracaoNamespace,
            ElementoSintaticoCSharp.DeclaracaoClasse,
            ElementoSintaticoCSharp.DeclaracaoInterface,
            ElementoSintaticoCSharp.DeclaracaoStruct,
            ElementoSintaticoCSharp.DeclaracaoRecord,
            ElementoSintaticoCSharp.DeclaracaoEnum,
            ElementoSintaticoCSharp.DeclaracaoDelegate,
            ElementoSintaticoCSharp.ParametroTipoGenerico,
            ElementoSintaticoCSharp.ReferenciaTipo
        ]);

        RegistrarGrupo("membros-metodos", "Propriedades e métodos", GrupoCategoria.MembrosEVariaveis,
        [
            ElementoSintaticoCSharp.DeclaracaoMetodo,
            ElementoSintaticoCSharp.DeclaracaoConstrutor,
            ElementoSintaticoCSharp.InvocacaoMetodo,
            ElementoSintaticoCSharp.DeclaracaoPropriedade,
            ElementoSintaticoCSharp.DeclaracaoCampo,
            ElementoSintaticoCSharp.DeclaracaoEvento,
            ElementoSintaticoCSharp.DeclaracaoMembroEnum,
            ElementoSintaticoCSharp.AcessoMembro
        ]);

        RegistrarGrupo("strings", "Strings", GrupoCategoria.Literais,
        [
            ElementoSintaticoCSharp.StringLiteral,
            ElementoSintaticoCSharp.StringInterpolada,
            ElementoSintaticoCSharp.CaractereLiteral
        ]);

        RegistrarGrupo("numeros", "Números", GrupoCategoria.Literais,
        [
            ElementoSintaticoCSharp.NumeroLiteral
        ]);

        RegistrarGrupo("comentarios", "Comentários", GrupoCategoria.Comentarios,
        [
            ElementoSintaticoCSharp.ComentarioLinha,
            ElementoSintaticoCSharp.ComentarioBloco,
            ElementoSintaticoCSharp.ComentarioDocumentacaoXml
        ]);

        RegistrarGrupo("operadores", "Operadores", GrupoCategoria.OperadoresEPontuacao,
        [
            ElementoSintaticoCSharp.Operador
        ]);

        RegistrarGrupo("atributos-diretivas", "Atributos e diretivas", GrupoCategoria.AtributosEDiretivas,
        [
            ElementoSintaticoCSharp.Atributo,
            ElementoSintaticoCSharp.DiretivaPreprocessador,
            ElementoSintaticoCSharp.CodigoDesativadoPreprocessador
        ]);

        return perfil;
    }
}

