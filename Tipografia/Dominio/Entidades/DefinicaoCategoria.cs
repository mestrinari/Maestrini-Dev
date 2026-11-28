using System;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Entidades;

/// <summary>
/// Entidade que define uma categoria tipográfica dentro de um perfil.
/// </summary>
public sealed class DefinicaoCategoria
{
    public IdentificadorCategoria Id { get; }
    public string NomeExibicao { get; private set; }
    public string Descricao { get; private set; }
    public GrupoCategoria Grupo { get; private set; }
    public EstiloTipografico EstiloPadrao { get; private set; }
    public int Prioridade { get; private set; }
    public bool Ativa { get; private set; }
    public OrigemClassificacao Origem { get; }

    public DefinicaoCategoria(
        IdentificadorCategoria id,
        string nomeExibicao,
        GrupoCategoria grupo = GrupoCategoria.Personalizado,
        EstiloTipografico? estiloPadrao = null,
        string descricao = "",
        int prioridade = 0,
        bool ativa = true,
        OrigemClassificacao origem = OrigemClassificacao.RoslynSintatico)
    {
        if (string.IsNullOrWhiteSpace(nomeExibicao))
            throw new ArgumentException("O nome de exibição da categoria não pode ser vazio.", nameof(nomeExibicao));

        Id = id;
        NomeExibicao = nomeExibicao.Trim();
        Descricao = descricao?.Trim() ?? string.Empty;
        Grupo = grupo;
        EstiloPadrao = estiloPadrao ?? EstiloTipografico.Vazio;
        Prioridade = prioridade;
        Ativa = ativa;
        Origem = origem;
    }

    public void AtualizarMetadados(string nomeExibicao, string? descricao = null, GrupoCategoria? grupo = null)
    {
        if (string.IsNullOrWhiteSpace(nomeExibicao))
            throw new ArgumentException("O nome de exibição da categoria não pode ser vazio.", nameof(nomeExibicao));

        NomeExibicao = nomeExibicao.Trim();
        if (descricao != null) Descricao = descricao.Trim();
        if (grupo.HasValue) Grupo = grupo.Value;
    }

    public void DefinirEstiloPadrao(EstiloTipografico estilo) =>
        EstiloPadrao = estilo ?? EstiloTipografico.Vazio;

    public void DefinirPrioridade(int prioridade) =>
        Prioridade = prioridade;

    public void DefinirAtiva(bool ativa) =>
        Ativa = ativa;

    public DefinicaoCategoria Clonar() => new(
        Id,
        NomeExibicao,
        Grupo,
        EstiloPadrao,
        Descricao,
        Prioridade,
        Ativa,
        Origem);
}

