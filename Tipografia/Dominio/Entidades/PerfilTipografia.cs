using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Entidades;

/// <summary>
/// Raiz de Agregado (DDD) que concentra toda a configuração de tipografia:
/// - Categorias registradas (do zero ou a partir de um padrão)
/// - Mapeamento de elementos sintáticos do Roslyn para categorias
/// - Regras manuais adicionais (regex por região e linguagem)
/// - Sobreposições de estilo personalizadas pelo usuário
/// </summary>
public sealed class PerfilTipografia
{
    public const string IdCategoriaTextoComum = "texto-comum";

    private readonly Dictionary<IdentificadorCategoria, DefinicaoCategoria> _categorias = new();
    private readonly Dictionary<ElementoSintaticoCSharp, IdentificadorCategoria> _mapeamentosRoslyn = new();
    private readonly List<RegraManualTipografia> _regrasManuais = new();
    private readonly Dictionary<IdentificadorCategoria, EstiloTipografico> _estilosPersonalizados = new();

    public string Nome { get; private set; }
    public string Descricao { get; private set; }
    public bool UsarAnaliseRoslyn { get; private set; }

    public IReadOnlyCollection<DefinicaoCategoria> Categorias => _categorias.Values;
    public IReadOnlyDictionary<ElementoSintaticoCSharp, IdentificadorCategoria> MapeamentosRoslyn => _mapeamentosRoslyn;
    public IReadOnlyList<RegraManualTipografia> RegrasManuais => _regrasManuais;
    public IReadOnlyDictionary<IdentificadorCategoria, EstiloTipografico> EstilosPersonalizados => _estilosPersonalizados;

    private PerfilTipografia(string nome, string descricao, bool usarAnaliseRoslyn)
    {
        if (string.IsNullOrWhiteSpace(nome))
            throw new ArgumentException("O nome do perfil de tipografia não pode ser vazio.", nameof(nome));

        Nome = nome.Trim();
        Descricao = descricao?.Trim() ?? string.Empty;
        UsarAnaliseRoslyn = usarAnaliseRoslyn;
    }

    /// <summary>
    /// Cria um perfil completamente vazio para você montar todas as categorias,
    /// mapeamentos Roslyn e regras manuais do zero.
    /// </summary>
    public static PerfilTipografia CriarVazio(
        string nome = "Perfil Personalizado",
        string descricao = "Perfil criado do zero.",
        bool usarAnaliseRoslyn = true)
    {
        return new PerfilTipografia(nome, descricao, usarAnaliseRoslyn);
    }

    public void AtualizarInformacoes(string nome, string? descricao = null, bool? usarAnaliseRoslyn = null)
    {
        if (string.IsNullOrWhiteSpace(nome))
            throw new ArgumentException("O nome do perfil não pode ser vazio.", nameof(nome));

        Nome = nome.Trim();
        if (descricao != null) Descricao = descricao.Trim();
        if (usarAnaliseRoslyn.HasValue) UsarAnaliseRoslyn = usarAnaliseRoslyn.Value;
    }

    // --- Gestão de Categorias ---

    public PerfilTipografia AdicionarOuAtualizarCategoria(DefinicaoCategoria categoria)
    {
        ArgumentNullException.ThrowIfNull(categoria);
        _categorias[categoria.Id] = categoria;
        return this;
    }

    public bool RemoverCategoria(IdentificadorCategoria categoriaId)
    {
        var removida = _categorias.Remove(categoriaId);
        if (!removida)
            return false;

        _estilosPersonalizados.Remove(categoriaId);

        foreach (var elemento in _mapeamentosRoslyn
                     .Where(par => par.Value.Equals(categoriaId))
                     .Select(par => par.Key)
                     .ToArray())
        {
            _mapeamentosRoslyn.Remove(elemento);
        }

        _regrasManuais.RemoveAll(regra => regra.CategoriaId.Equals(categoriaId));
        return true;
    }

    public bool PossuiCategoria(IdentificadorCategoria categoriaId) =>
        _categorias.ContainsKey(categoriaId);

    public DefinicaoCategoria? ObterCategoria(IdentificadorCategoria categoriaId) =>
        _categorias.TryGetValue(categoriaId, out var categoria) ? categoria : null;

    // --- Mapeamento Roslyn -> Categoria ---

    public PerfilTipografia MapearElementoRoslyn(
        ElementoSintaticoCSharp elemento,
        IdentificadorCategoria categoriaId)
    {
        if (!_categorias.ContainsKey(categoriaId))
            throw new InvalidOperationException(
                $"A categoria '{categoriaId}' precisa ser cadastrada antes de receber o mapeamento de '{elemento}'.");

        _mapeamentosRoslyn[elemento] = categoriaId;
        return this;
    }

    public bool RemoverMapeamentoRoslyn(ElementoSintaticoCSharp elemento) =>
        _mapeamentosRoslyn.Remove(elemento);

    public IdentificadorCategoria? ResolverCategoriaParaElemento(ElementoSintaticoCSharp elemento)
    {
        if (!_mapeamentosRoslyn.TryGetValue(elemento, out var categoriaId))
            return null;

        if (_categorias.TryGetValue(categoriaId, out var definicao) && definicao.Ativa)
            return categoriaId;

        return null;
    }

    // --- Regras Manuais ---

    public PerfilTipografia AdicionarOuAtualizarRegraManual(RegraManualTipografia regra)
    {
        ArgumentNullException.ThrowIfNull(regra);

        if (!_categorias.ContainsKey(regra.CategoriaId))
            throw new InvalidOperationException(
                $"A categoria '{regra.CategoriaId}' precisa ser cadastrada antes de vincular a regra manual '{regra.Id}'.");

        var indice = _regrasManuais.FindIndex(r => string.Equals(r.Id, regra.Id, StringComparison.OrdinalIgnoreCase));
        if (indice >= 0)
            _regrasManuais[indice] = regra;
        else
            _regrasManuais.Add(regra);

        return this;
    }

    public bool RemoverRegraManual(string regraId) =>
        _regrasManuais.RemoveAll(r => string.Equals(r.Id, regraId, StringComparison.OrdinalIgnoreCase)) > 0;

    // --- Estilos Personalizados ---

    public PerfilTipografia DefinirEstiloPersonalizado(
        IdentificadorCategoria categoriaId,
        EstiloTipografico estilo)
    {
        ArgumentNullException.ThrowIfNull(estilo);

        if (!_categorias.ContainsKey(categoriaId))
            throw new InvalidOperationException(
                $"A categoria '{categoriaId}' não existe neste perfil.");

        if (!estilo.PossuiAlgumValor)
            _estilosPersonalizados.Remove(categoriaId);
        else
            _estilosPersonalizados[categoriaId] = estilo;

        return this;
    }

    public bool LimparEstiloPersonalizado(IdentificadorCategoria categoriaId) =>
        _estilosPersonalizados.Remove(categoriaId);

    public void LimparTodosEstilosPersonalizados() =>
        _estilosPersonalizados.Clear();

    /// <summary>
    /// Resolve o estilo final de uma categoria combinando:
    /// 1) Estilo padrão da categoria
    /// 2) Estilo personalizado salvo pelo usuário (se houver)
    /// </summary>
    public EstiloTipografico? ObterEstiloEfetivo(IdentificadorCategoria categoriaId)
    {
        if (!_categorias.TryGetValue(categoriaId, out var definicao) || !definicao.Ativa)
            return null;

        var estilo = definicao.EstiloPadrao;
        if (_estilosPersonalizados.TryGetValue(categoriaId, out var personalizado))
            estilo = estilo.MesclarCom(personalizado);

        return estilo.PossuiAlgumValor ? estilo : null;
    }

    internal bool TemMesmaConfiguracaoDeAnalise(PerfilTipografia outro)
    {
        if (UsarAnaliseRoslyn != outro.UsarAnaliseRoslyn || _categorias.Count != outro._categorias.Count
            || _mapeamentosRoslyn.Count != outro._mapeamentosRoslyn.Count || _regrasManuais.Count != outro._regrasManuais.Count)
            return false;

        foreach (var (id, categoria) in _categorias)
            if (!outro._categorias.TryGetValue(id, out var outra) || categoria.Ativa != outra.Ativa
                || categoria.Prioridade != outra.Prioridade)
                return false;

        foreach (var (elemento, categoria) in _mapeamentosRoslyn)
            if (!outro._mapeamentosRoslyn.TryGetValue(elemento, out var outraCategoria) || categoria != outraCategoria)
                return false;

        // A ordem das regras desempata correspondências de mesma prioridade.
        for (var i = 0; i < _regrasManuais.Count; i++)
            if (!_regrasManuais[i].TemMesmaConfiguracaoDeAnalise(outro._regrasManuais[i]))
                return false;

        return true;
    }

    /// <summary>
    /// Clona este perfil completo para criar variações sem afetar o original.
    /// </summary>
    public PerfilTipografia Clonar(string? novoNome = null, string? novaDescricao = null)
    {
        var copia = new PerfilTipografia(
            novoNome ?? $"{Nome} (Cópia)",
            novaDescricao ?? Descricao,
            UsarAnaliseRoslyn);

        foreach (var categoria in _categorias.Values)
            copia.AdicionarOuAtualizarCategoria(categoria.Clonar());

        foreach (var (elemento, categoriaId) in _mapeamentosRoslyn)
            copia.MapearElementoRoslyn(elemento, categoriaId);

        foreach (var regra in _regrasManuais)
            copia.AdicionarOuAtualizarRegraManual(regra.Clonar());

        foreach (var (categoriaId, estilo) in _estilosPersonalizados)
            copia.DefinirEstiloPersonalizado(categoriaId, estilo);

        return copia;
    }
}

