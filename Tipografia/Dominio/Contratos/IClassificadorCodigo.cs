using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Dominio.Contratos;

/// <summary>
/// Contrato de domínio para classificar um código-fonte em trechos tipográficos
/// de acordo com um <see cref="PerfilTipografia"/>.
/// </summary>
public interface IClassificadorCodigo
{
    bool SuportaLinguagem(string linguagem);

    /// <summary>Indica se o provedor distingue código, comentários e literais.</summary>
    bool IdentificaRegioesSintaticas => true;

    /// <summary>Indica se o provedor respeita a opção de análise Roslyn do perfil.</summary>
    bool DependeDaOpcaoRoslyn => true;

    IEnumerable<DefinicaoCategoria> CriarCategorias(string linguagem) => [];

    (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto,
        string linguagem,
        PerfilTipografia perfil,
        CancellationToken cancelamento = default);
}

