using System.Collections.Generic;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Catalogo;

/// <summary>
/// Paleta oficial de referência do Visual Studio (tema Dark para C# / Roslyn).
/// O Roslyn em si fornece apenas os tipos de classificação sintática/semântica;
/// estas são as cores padrão usadas pelo Visual Studio para cada elemento C#.
/// </summary>
public static class TemaPadraoVisualStudioRoslyn
{
    public static EstiloTipografico EstiloTextoComum { get; } = new(corHex: "#DCDCDC");
    public static EstiloTipografico EstiloMarcadorTodo { get; } = new(corHex: "#FFCA7A", pesoFonte: "Bold");

    private static readonly Dictionary<ElementoSintaticoCSharp, EstiloTipografico> EstilosPorElemento = new()
    {
        // Palavras-chave
        [ElementoSintaticoCSharp.PalavraChave] = new(corHex: "#569CD6"),
        [ElementoSintaticoCSharp.PalavraChaveControleFluxo] = new(corHex: "#D8A0DF"),
        [ElementoSintaticoCSharp.PalavraChaveContextual] = new(corHex: "#569CD6"),
        [ElementoSintaticoCSharp.TipoPrimitivo] = new(corHex: "#569CD6"),
        [ElementoSintaticoCSharp.LiteralBooleanoOuNulo] = new(corHex: "#569CD6"),

        // Declarações e referências de tipos
        [ElementoSintaticoCSharp.DeclaracaoNamespace] = new(corHex: "#DCDCDC"),
        [ElementoSintaticoCSharp.DeclaracaoClasse] = new(corHex: "#4EC9B0"),
        [ElementoSintaticoCSharp.DeclaracaoInterface] = new(corHex: "#B8D7A3"),
        [ElementoSintaticoCSharp.DeclaracaoStruct] = new(corHex: "#86C691"),
        [ElementoSintaticoCSharp.DeclaracaoRecord] = new(corHex: "#4EC9B0"),
        [ElementoSintaticoCSharp.DeclaracaoEnum] = new(corHex: "#B8D7A3"),
        [ElementoSintaticoCSharp.DeclaracaoDelegate] = new(corHex: "#4EC9B0"),
        [ElementoSintaticoCSharp.ParametroTipoGenerico] = new(corHex: "#B8D7A3"),
        [ElementoSintaticoCSharp.ReferenciaTipo] = new(corHex: "#4EC9B0"),

        // Membros, métodos e variáveis
        [ElementoSintaticoCSharp.DeclaracaoMetodo] = new(corHex: "#DCDCAA"),
        [ElementoSintaticoCSharp.DeclaracaoConstrutor] = new(corHex: "#4EC9B0"),
        [ElementoSintaticoCSharp.InvocacaoMetodo] = new(corHex: "#DCDCAA"),
        [ElementoSintaticoCSharp.DeclaracaoPropriedade] = new(corHex: "#DCDCDC"),
        [ElementoSintaticoCSharp.DeclaracaoCampo] = new(corHex: "#DCDCDC"),
        [ElementoSintaticoCSharp.DeclaracaoEvento] = new(corHex: "#DCDCDC"),
        [ElementoSintaticoCSharp.DeclaracaoMembroEnum] = new(corHex: "#B8D7A3"),
        [ElementoSintaticoCSharp.AcessoMembro] = new(corHex: "#9CDCFE"),
        [ElementoSintaticoCSharp.DeclaracaoParametro] = new(corHex: "#9CDCFE"),
        [ElementoSintaticoCSharp.DeclaracaoVariavelLocal] = new(corHex: "#9CDCFE"),
        [ElementoSintaticoCSharp.IdentificadorComum] = new(corHex: "#9CDCFE"),

        // Atributos e pré-processador
        [ElementoSintaticoCSharp.Atributo] = new(corHex: "#4EC9B0"),
        [ElementoSintaticoCSharp.DiretivaPreprocessador] = new(corHex: "#9B9B9B"),
        [ElementoSintaticoCSharp.CodigoDesativadoPreprocessador] = new(corHex: "#6A6A6A"),

        // Literais
        [ElementoSintaticoCSharp.StringLiteral] = new(corHex: "#D69D85"),
        [ElementoSintaticoCSharp.StringInterpolada] = new(corHex: "#D69D85"),
        [ElementoSintaticoCSharp.CaractereLiteral] = new(corHex: "#D69D85"),
        [ElementoSintaticoCSharp.NumeroLiteral] = new(corHex: "#B5CEA8"),

        // Comentários
        [ElementoSintaticoCSharp.ComentarioLinha] = new(corHex: "#57A64A"),
        [ElementoSintaticoCSharp.ComentarioBloco] = new(corHex: "#57A64A"),
        [ElementoSintaticoCSharp.ComentarioDocumentacaoXml] = new(corHex: "#608B4E"),

        // Operadores e pontuação
        [ElementoSintaticoCSharp.Operador] = new(corHex: "#B4B4B4"),
        [ElementoSintaticoCSharp.Pontuacao] = new(corHex: "#B4B4B4")
    };

    public static EstiloTipografico ObterEstiloParaElemento(ElementoSintaticoCSharp elemento) =>
        EstilosPorElemento.TryGetValue(elemento, out var estilo) ? estilo : EstiloTextoComum;

    /// <summary>
    /// Aplica as cores padrão do Visual Studio (C# / Roslyn) em todas as categorias
    /// mapeadas de um perfil existente.
    /// </summary>
    public static int AplicarNoPerfil(PerfilTipografia perfil)
    {
        var atualizadas = new HashSet<IdentificadorCategoria>();

        var textoComum = perfil.ObterCategoria(PerfilTipografia.IdCategoriaTextoComum);
        if (textoComum != null)
        {
            textoComum.DefinirEstiloPadrao(EstiloTextoComum);
            perfil.LimparEstiloPersonalizado(textoComum.Id);
            atualizadas.Add(textoComum.Id);
        }

        foreach (var (elemento, categoriaId) in perfil.MapeamentosRoslyn)
        {
            if (atualizadas.Contains(categoriaId))
                continue;

            var definicao = perfil.ObterCategoria(categoriaId);
            if (definicao == null)
                continue;

            definicao.DefinirEstiloPadrao(ObterEstiloParaElemento(elemento));
            perfil.LimparEstiloPersonalizado(categoriaId);
            atualizadas.Add(categoriaId);
        }

        var todo = perfil.ObterCategoria("marcador-todo");
        if (todo != null && !atualizadas.Contains(todo.Id))
        {
            todo.DefinirEstiloPadrao(EstiloMarcadorTodo);
            perfil.LimparEstiloPersonalizado(todo.Id);
            atualizadas.Add(todo.Id);
        }

        return atualizadas.Count;
    }
}

