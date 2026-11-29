using System;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Aplicacao.Servicos;

public static class CompositorPerfisTipografia
{
    /// <summary>
    /// Cria um perfil independente. A camada superior prevalece nos metadados e na
    /// classificação. Cada propriedade visual ausente é herdada da camada base.
    /// </summary>
    public static PerfilTipografia Sobrepor(PerfilTipografia perfilBase, PerfilTipografia camadaSuperior)
    {
        ArgumentNullException.ThrowIfNull(perfilBase);
        ArgumentNullException.ThrowIfNull(camadaSuperior);

        var resultado = perfilBase.Clonar(perfilBase.Nome);
        resultado.AtualizarInformacoes(resultado.Nome, usarAnaliseRoslyn: camadaSuperior.UsarAnaliseRoslyn);

        foreach (var categoria in camadaSuperior.Categorias)
        {
            var copia = categoria.Clonar();
            var estiloBase = ObterEstilo(perfilBase, categoria.Id);
            copia.DefinirEstiloPadrao(estiloBase.MesclarCom(ObterEstilo(camadaSuperior, categoria.Id)));
            resultado.AdicionarOuAtualizarCategoria(copia);
            resultado.LimparEstiloPersonalizado(copia.Id);
        }

        foreach (var (elemento, categoria) in camadaSuperior.MapeamentosRoslyn)
            resultado.MapearElementoRoslyn(elemento, categoria);

        foreach (var regra in camadaSuperior.RegrasManuais)
        {
            // Em empate de prioridade, as regras superiores vêm depois das herdadas.
            resultado.RemoverRegraManual(regra.Id);
            resultado.AdicionarOuAtualizarRegraManual(regra.Clonar());
        }

        return resultado;
    }

    private static EstiloTipografico ObterEstilo(PerfilTipografia perfil, IdentificadorCategoria id)
    {
        // Uma categoria desativada ainda conserva o estilo para eventual reativação.
        var estilo = perfil.ObterCategoria(id)?.EstiloPadrao ?? EstiloTipografico.Vazio;
        return perfil.EstilosPersonalizados.TryGetValue(id, out var personalizado)
            ? estilo.MesclarCom(personalizado)
            : estilo;
    }
}
