using System;
using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Aplicacao.Servicos;

/// <summary>
/// Serviço de aplicação responsável por orquestrar a classificação de um documento:
/// 1) Classificadores de código registrados (ex.: Roslyn para C#)
/// 2) Motor de regras manuais respeitando as regiões reais detectadas
/// 3) Consolidação em um <see cref="ResultadoClassificacao"/> imutável
/// </summary>
public sealed class ServicoClassificacaoTipografia
{
    private readonly IReadOnlyList<IClassificadorCodigo> _classificadores;
    private readonly IMotorRegrasManuais _motorRegrasManuais;

    public ServicoClassificacaoTipografia(
        IEnumerable<IClassificadorCodigo> classificadores,
        IMotorRegrasManuais motorRegrasManuais)
    {
        ArgumentNullException.ThrowIfNull(classificadores);
        ArgumentNullException.ThrowIfNull(motorRegrasManuais);

        _classificadores = new List<IClassificadorCodigo>(classificadores);
        _motorRegrasManuais = motorRegrasManuais;
    }

    public ResultadoClassificacao Classificar(
        InstantaneoDocumento documento,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(documento);
        ArgumentNullException.ThrowIfNull(perfil);

        if (string.IsNullOrEmpty(documento.Texto))
            return new ResultadoClassificacao(documento.Versao, documento.Linguagem, [], []);

        var trechos = new List<TrechoClassificado>();
        IReadOnlyList<RegiaoSintatica>? regioes = null;

        if (perfil.UsarAnaliseRoslyn)
        {
            foreach (var classificador in _classificadores)
            {
                if (cancelamento.IsCancellationRequested)
                    return ResultadoClassificacao.Vazio;

                if (!classificador.SuportaLinguagem(documento.Linguagem))
                    continue;

                var resultadoClassificador = classificador.Classificar(
                    documento.Texto,
                    documento.Linguagem,
                    perfil,
                    cancelamento);

                if (cancelamento.IsCancellationRequested)
                    return ResultadoClassificacao.Vazio;

                if (resultadoClassificador.Trechos.Count > 0)
                    trechos.AddRange(resultadoClassificador.Trechos);

                if (classificador.IdentificaRegioesSintaticas)
                    regioes = resultadoClassificador.Regioes;

                break;
            }
        }

        if (cancelamento.IsCancellationRequested)
            return ResultadoClassificacao.Vazio;

        var regrasManuais = _motorRegrasManuais.AplicarComDiagnosticos(
            documento.Texto,
            documento.Linguagem,
            perfil,
            regioes,
            cancelamento);

        if (cancelamento.IsCancellationRequested)
            return ResultadoClassificacao.Vazio;

        if (regrasManuais.Trechos.Count > 0)
            trechos.AddRange(regrasManuais.Trechos);

        return new ResultadoClassificacao(
            documento.Versao,
            documento.Linguagem,
            trechos,
            regioes ?? [],
            regrasManuais.Diagnosticos);
    }
}

