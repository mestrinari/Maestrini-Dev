using System;
using MaestriniDev.Windows;

namespace MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;

/// <summary>
/// Metadados de uma peça individual selecionável no quebra-cabeça de expressões regulares.
/// </summary>
public sealed class DefinicaoPecaRegex
{
    private readonly Func<string?, RegexPeca> _gerador;

    public string Id { get; }
    public GrupoPecaRegex Grupo { get; }
    public string NomeExibicao { get; }
    public string Descricao { get; }
    public bool PrecisaParametro { get; }
    public string RotuloParametro { get; }
    public string ExemploParametro { get; }

    public DefinicaoPecaRegex(
        string id,
        GrupoPecaRegex grupo,
        string nomeExibicao,
        string descricao,
        RegexPeca pecaFixa)
        : this(id, grupo, nomeExibicao, descricao, _ => pecaFixa, precisaParametro: false)
    {
    }

    public DefinicaoPecaRegex(
        string id,
        GrupoPecaRegex grupo,
        string nomeExibicao,
        string descricao,
        Func<string?, RegexPeca> gerador,
        bool precisaParametro,
        string rotuloParametro = "Valor da peça",
        string exemploParametro = "")
    {
        Id = id;
        Grupo = grupo;
        NomeExibicao = nomeExibicao;
        Descricao = descricao;
        _gerador = gerador;
        PrecisaParametro = precisaParametro;
        RotuloParametro = rotuloParametro;
        ExemploParametro = exemploParametro;
    }

    public RegexPeca GerarPeca(string? parametro) => _gerador(parametro);

    public override string ToString() => NomeExibicao;
}

