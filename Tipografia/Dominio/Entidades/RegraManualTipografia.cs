using System;
using System.Collections.Generic;
using System.Linq;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Entidades;

/// <summary>
/// Entidade que representa uma regra manual (baseada em expressão regular) que pode ser
/// adicionada em qualquer perfil — seja em um perfil existente do Roslyn ou criado do zero.
/// </summary>
public sealed class RegraManualTipografia
{
    public string Id { get; }
    public IdentificadorCategoria CategoriaId { get; }
    public string PadraoRegex { get; }
    public IReadOnlyList<string> Linguagens { get; }
    public RegiaoCodigo Regiao { get; }
    public string? GrupoCaptura { get; }
    public int Prioridade { get; }
    public bool IgnorarMaiusculas { get; }
    public bool Ativa { get; private set; }
    public int MargemCaracteresAntes { get; }
    public int MargemCaracteresDepois { get; }

    public RegraManualTipografia(
        string id,
        IdentificadorCategoria categoriaId,
        string padraoRegex,
        IEnumerable<string>? linguagens = null,
        RegiaoCodigo regiao = RegiaoCodigo.Qualquer,
        string? grupoCaptura = null,
        int prioridade = 50,
        bool ignorarMaiusculas = false,
        bool ativa = true,
        int margemCaracteresAntes = 0,
        int margemCaracteresDepois = 0)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("O identificador da regra manual não pode ser vazio.", nameof(id));
        if (string.IsNullOrWhiteSpace(padraoRegex))
            throw new ArgumentException("O padrão regex da regra manual não pode ser vazio.", nameof(padraoRegex));

        Id = id.Trim();
        CategoriaId = categoriaId;
        PadraoRegex = padraoRegex;
        Linguagens = (linguagens ?? [])
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Regiao = regiao;
        GrupoCaptura = string.IsNullOrWhiteSpace(grupoCaptura) ? null : grupoCaptura.Trim();
        Prioridade = prioridade;
        IgnorarMaiusculas = ignorarMaiusculas;
        Ativa = ativa;
        MargemCaracteresAntes = Math.Max(0, margemCaracteresAntes);
        MargemCaracteresDepois = Math.Max(0, margemCaracteresDepois);
    }

    public bool AplicaSeALinguagem(string linguagem)
    {
        if (Linguagens.Count == 0)
            return true;

        return Linguagens.Any(l => string.Equals(l, linguagem, StringComparison.OrdinalIgnoreCase));
    }

    public void DefinirAtiva(bool ativa) => Ativa = ativa;

    internal bool TemMesmaConfiguracaoDeAnalise(RegraManualTipografia outra) =>
        Id == outra.Id
        && CategoriaId == outra.CategoriaId
        && PadraoRegex == outra.PadraoRegex
        && Regiao == outra.Regiao
        && GrupoCaptura == outra.GrupoCaptura
        && Prioridade == outra.Prioridade
        && IgnorarMaiusculas == outra.IgnorarMaiusculas
        && Ativa == outra.Ativa
        && MargemCaracteresAntes == outra.MargemCaracteresAntes
        && MargemCaracteresDepois == outra.MargemCaracteresDepois
        && Linguagens.SequenceEqual(outra.Linguagens, StringComparer.OrdinalIgnoreCase);

    public RegraManualTipografia Clonar() => new(
        Id,
        CategoriaId,
        PadraoRegex,
        Linguagens,
        Regiao,
        GrupoCaptura,
        Prioridade,
        IgnorarMaiusculas,
        Ativa,
        MargemCaracteresAntes,
        MargemCaracteresDepois);
}

