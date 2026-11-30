using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Contratos;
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
    internal static (int Categorias, int Mapeamentos) AdicionarCategoriasAusentes(
        PerfilTipografia perfil, string linguagem, IEnumerable<IClassificadorCodigo> classificadores)
    {
        var ehCSharp = linguagem.Equals("CS", StringComparison.OrdinalIgnoreCase)
            || linguagem.Equals("C#", StringComparison.OrdinalIgnoreCase)
            || linguagem.Equals(".cs", StringComparison.OrdinalIgnoreCase)
            || linguagem.Equals("CSharp", StringComparison.OrdinalIgnoreCase)
            || linguagem.Equals("C#LogTOJSON", StringComparison.OrdinalIgnoreCase);
        var padraoRoslyn = ehCSharp ? CriarPadraoRoslynCompleto(incluirExemplosRegrasManuais: false) : null;
        var categorias = padraoRoslyn?.Categorias ?? CategoriasDaLinguagem().ToArray();
        var adicionadas = 0;
        foreach (var categoria in categorias)
        {
            if (perfil.PossuiCategoria(categoria.Id)) continue;
            perfil.AdicionarOuAtualizarCategoria(categoria);
            adicionadas++;
        }

        var mapeamentos = 0;
        if (padraoRoslyn is not null)
            foreach (var (elemento, categoria) in padraoRoslyn.MapeamentosRoslyn)
            {
                if (perfil.MapeamentosRoslyn.ContainsKey(elemento)) continue;
                perfil.MapearElementoRoslyn(elemento, categoria);
                mapeamentos++;
            }

        return (adicionadas, mapeamentos);

        IEnumerable<DefinicaoCategoria> CategoriasDaLinguagem()
        {
            yield return new(PerfilTipografia.IdCategoriaTextoComum, "Texto comum", GrupoCategoria.Base, origem: OrigemClassificacao.Base);
            var classificador = classificadores.FirstOrDefault(item => item.SuportaLinguagem(linguagem));
            if (classificador is not null)
                foreach (var categoria in classificador.CriarCategorias(linguagem))
                    yield return categoria;
        }
    }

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
            TemaPadraoVisualStudioRoslyn.EstiloTextoComum,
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
                TemaPadraoVisualStudioRoslyn.ObterEstiloParaElemento(elemento),
                descricao,
                prioridade,
                ativa: true,
                origem: OrigemClassificacao.RoslynSintatico));

            perfil.MapearElementoRoslyn(elemento, id);
        }

        // Palavras-chave
        Registrar(ElementoSintaticoCSharp.PalavraChave, "palavra-chave", "Palavras-chave (public, static, class, new, using)", GrupoCategoria.PalavrasChave, "Modificadores e palavras reservadas gerais do C#.");
        Registrar(ElementoSintaticoCSharp.PalavraChaveControleFluxo, "controle-fluxo", "Controle de fluxo (if, else, switch, for, return, await)", GrupoCategoria.PalavrasChave, "if, else, switch, case, for, foreach, while, return, try, catch, await, throw.");
        Registrar(ElementoSintaticoCSharp.PalavraChaveContextual, "palavra-chave-contextual", "Contextuais (var, async, partial, record, where, select)", GrupoCategoria.PalavrasChave, "var, async, partial, record, init, where, select, nameof, with.");
        Registrar(ElementoSintaticoCSharp.TipoPrimitivo, "tipo-primitivo", "Tipos primitivos (int, string, bool, double, void)", GrupoCategoria.PalavrasChave, "int, string, bool, double, decimal, float, long, char, object, void.");
        Registrar(ElementoSintaticoCSharp.LiteralBooleanoOuNulo, "booleano-nulo", "true / false / null / default", GrupoCategoria.PalavrasChave, "Literais booleanos, null e default.");

        // Declarações e referências de tipos
        Registrar(ElementoSintaticoCSharp.DeclaracaoNamespace, "declaracao-namespace", "namespace", GrupoCategoria.TiposEDeclaracoes, "Nomes declarados em instruções namespace.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoClasse, "declaracao-classe", "Declaração de class", GrupoCategoria.TiposEDeclaracoes, "Nome de classes em declarações class.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoInterface, "declaracao-interface", "Declaração de interface", GrupoCategoria.TiposEDeclaracoes, "Nome de interfaces em declarações interface.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoStruct, "declaracao-struct", "Declaração de struct", GrupoCategoria.TiposEDeclaracoes, "Nome de structs em declarações struct.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoRecord, "declaracao-record", "Declaração de record", GrupoCategoria.TiposEDeclaracoes, "Nome de records em declarações record.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoEnum, "declaracao-enum", "Declaração de enum", GrupoCategoria.TiposEDeclaracoes, "Nome de enums em declarações enum.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoDelegate, "declaracao-delegate", "Declaração de delegate", GrupoCategoria.TiposEDeclaracoes, "Nome de delegates em declarações delegate.");
        Registrar(ElementoSintaticoCSharp.ParametroTipoGenerico, "parametro-generico", "Generic (<T>, <TResult>)", GrupoCategoria.TiposEDeclaracoes, "Parâmetros de tipo genérico como T, TChave, TValor.");
        Registrar(ElementoSintaticoCSharp.ReferenciaTipo, "referencia-tipo", "Referência de tipo (new Tipo, retorno, herança)", GrupoCategoria.TiposEDeclaracoes, "Uso de tipos em variáveis, retornos, herança, casts e new Tipo().");

        // Membros e variáveis
        Registrar(ElementoSintaticoCSharp.DeclaracaoMetodo, "declaracao-metodo", "Declaração de método / function", GrupoCategoria.MembrosEVariaveis, "Nome de métodos e funções locais declaradas.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoConstrutor, "declaracao-construtor", "Construtor (ctor)", GrupoCategoria.MembrosEVariaveis, "Nome de construtores e destrutores.");
        Registrar(ElementoSintaticoCSharp.InvocacaoMetodo, "invocacao-metodo", "Chamada de método — Metodo()", GrupoCategoria.MembrosEVariaveis, "Invocações de métodos e funções.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoPropriedade, "declaracao-propriedade", "Propriedade (get / set)", GrupoCategoria.MembrosEVariaveis, "Nome de propriedades declaradas.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoCampo, "declaracao-campo", "Campo / const de classe", GrupoCategoria.MembrosEVariaveis, "Nome de campos e constantes de classe.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoEvento, "declaracao-evento", "event", GrupoCategoria.MembrosEVariaveis, "Nome de eventos declarados.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoMembroEnum, "membro-enum", "Item de enum", GrupoCategoria.MembrosEVariaveis, "Itens declarados dentro de um enum.");
        Registrar(ElementoSintaticoCSharp.AcessoMembro, "acesso-membro", "Acesso a membro (objeto.Propriedade)", GrupoCategoria.MembrosEVariaveis, "Propriedades ou campos acessados após ponto.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoParametro, "parametro", "Parâmetro", GrupoCategoria.MembrosEVariaveis, "Parâmetros de métodos, construtores e lambdas.");
        Registrar(ElementoSintaticoCSharp.DeclaracaoVariavelLocal, "variavel-local", "Variável local", GrupoCategoria.MembrosEVariaveis, "Variáveis declaradas dentro de métodos e blocos.");
        Registrar(ElementoSintaticoCSharp.IdentificadorComum, "identificador-comum", "Identificador comum", GrupoCategoria.MembrosEVariaveis, "Demais identificadores no código.", prioridade: 5);

        // Atributos e pré-processador
        Registrar(ElementoSintaticoCSharp.Atributo, "atributo-csharp", "Atributo ([Obsolete], [HttpGet])", GrupoCategoria.AtributosEDiretivas, "Atributos entre colchetes.");
        Registrar(ElementoSintaticoCSharp.DiretivaPreprocessador, "diretiva-preprocessador", "Diretiva (#if, #region, #nullable)", GrupoCategoria.AtributosEDiretivas, "Diretivas de pré-processamento C#.");
        Registrar(ElementoSintaticoCSharp.CodigoDesativadoPreprocessador, "codigo-desativado", "Código desativado (#if falso)", GrupoCategoria.AtributosEDiretivas, "Trechos inativos por diretivas condicionais.");

        // Literais
        Registrar(ElementoSintaticoCSharp.StringLiteral, "string-literal", "string (\"...\", @\"...\", \"\"\"...\"\"\")", GrupoCategoria.Literais, "Strings normais, verbatim e raw multilinha.");
        Registrar(ElementoSintaticoCSharp.StringInterpolada, "string-interpolada", "string interpolada ($\"...\")", GrupoCategoria.Literais, "Partes textuais e delimitadores de strings interpoladas.");
        Registrar(ElementoSintaticoCSharp.CaractereLiteral, "caractere-literal", "char ('a')", GrupoCategoria.Literais, "Literais de caractere.");
        Registrar(ElementoSintaticoCSharp.NumeroLiteral, "numero-literal", "Números", GrupoCategoria.Literais, "Inteiros, decimais, hexadecimais e binários.");

        // Comentários
        Registrar(ElementoSintaticoCSharp.ComentarioLinha, "comentario-linha", "Comentário de linha (//)", GrupoCategoria.Comentarios, "Comentários de uma linha iniciados por //.");
        Registrar(ElementoSintaticoCSharp.ComentarioBloco, "comentario-bloco", "Comentário de bloco (/* ... */)", GrupoCategoria.Comentarios, "Comentários multilinha /* ... */.");
        Registrar(ElementoSintaticoCSharp.ComentarioDocumentacaoXml, "comentario-xml", "Comentário XML (///)", GrupoCategoria.Comentarios, "Comentários de documentação /// e /** ... */.");

        // Operadores e pontuação
        Registrar(ElementoSintaticoCSharp.Operador, "operador", "Operadores (+, =, =>, ??, ==)", GrupoCategoria.OperadoresEPontuacao, "Operadores aritméticos, lógicos, relacionais, lambda e atribuição.");
        Registrar(ElementoSintaticoCSharp.Pontuacao, "pontuacao", "Pontuação ({ }, ( ), [ ], ; , .)", GrupoCategoria.OperadoresEPontuacao, "Chaves, parênteses, colchetes, ponto e vírgula e vírgulas.");

        if (incluirExemplosRegrasManuais)
        {
            perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                "marcador-todo",
                "Marcadores TODO / FIXME / HACK",
                GrupoCategoria.RegraManual,
                TemaPadraoVisualStudioRoslyn.EstiloMarcadorTodo,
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
            var estiloPadrao = elementos.Length > 0
                ? TemaPadraoVisualStudioRoslyn.ObterEstiloParaElemento(elementos[0])
                : EstiloTipografico.Vazio;

            perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                id,
                nomeExibicao,
                grupo,
                estiloPadrao,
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

