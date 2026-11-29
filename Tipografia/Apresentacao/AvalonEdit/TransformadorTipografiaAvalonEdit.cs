using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Apresentacao.AvalonEdit;

/// <summary>
/// Sobreposição visual manual aplicada diretamente a uma seleção de texto do editor.
/// </summary>
public sealed record SobreposicaoSelecao(IntervaloTexto Intervalo, EstiloTipografico Estilo);

/// <summary>
/// Transformador visual do AvalonEdit desacoplado de janelas específicas.
/// Nunca executa parsing dentro de <see cref="ColorizeLine"/>: apenas consome os trechos
/// já classificados pelo <see cref="ResultadoClassificacao"/> que cruzam a linha atual.
/// </summary>
public sealed class TransformadorTipografiaAvalonEdit : DocumentColorizingTransformer
{
    private static readonly TextDecorationCollection DecoracoesVazias = CriarDecoracoesVazias();
    private readonly Func<PerfilTipografia> _obterPerfil;
    private readonly Func<ResultadoClassificacao> _obterResultado;
    private readonly Func<IReadOnlyList<SobreposicaoSelecao>> _obterSelecoes;

    public TransformadorTipografiaAvalonEdit(
        Func<PerfilTipografia> obterPerfil,
        Func<ResultadoClassificacao> obterResultado,
        Func<IReadOnlyList<SobreposicaoSelecao>>? obterSelecoes = null)
    {
        ArgumentNullException.ThrowIfNull(obterPerfil);
        ArgumentNullException.ThrowIfNull(obterResultado);

        _obterPerfil = obterPerfil;
        _obterResultado = obterResultado;
        _obterSelecoes = obterSelecoes ?? (static () => []);
    }

    protected override void ColorizeLine(DocumentLine linha)
    {
        if (linha.Length == 0)
            return;

        var perfil = _obterPerfil();
        if (perfil == null)
            return;

        var inicioLinha = linha.Offset;
        var fimLinha = linha.EndOffset;

        // 1) Estilo base do documento (Texto comum)
        var estiloBase = perfil.ObterEstiloEfetivo(PerfilTipografia.IdCategoriaTextoComum);
        if (estiloBase != null)
            AplicarIntervalo(inicioLinha, fimLinha, estiloBase);

        // 2) Classificação sintática (Roslyn) + Regras manuais (já ordenadas por precedência)
        var resultado = _obterResultado();
        if (resultado != null)
        {
            var trechos = resultado.ObterTrechosNoIntervalo(inicioLinha, fimLinha);
            for (var i = 0; i < trechos.Count; i++)
            {
                var trecho = trechos[i];
                var estilo = perfil.ObterEstiloEfetivo(trecho.CategoriaId);
                if (estilo == null)
                    continue;

                var recortado = trecho.Intervalo.Recortar(inicioLinha, fimLinha);
                if (recortado.HasValue)
                    AplicarIntervalo(recortado.Value.Inicio, recortado.Value.Fim, estilo);
            }
        }

        // 3) Formatação manual de seleção (maior precedência)
        var selecoes = _obterSelecoes();
        for (var i = 0; i < selecoes.Count; i++)
        {
            var selecao = selecoes[i];
            var recortado = selecao.Intervalo.Recortar(inicioLinha, fimLinha);
            if (recortado.HasValue)
                AplicarIntervalo(recortado.Value.Inicio, recortado.Value.Fim, selecao.Estilo);
        }
    }

    private void AplicarIntervalo(int inicio, int fim, EstiloTipografico estilo)
    {
        if (inicio >= fim || !estilo.PossuiAlgumValor)
            return;

        var pincel = ConversorEstiloWpf.ConverterCor(estilo.CorHex);
        var fundo = ConversorEstiloWpf.ConverterCor(estilo.CorFundoHex);
        var familia = ConversorEstiloWpf.ConverterFamiliaFonte(estilo.FamiliaFonte);
        var peso = ConversorEstiloWpf.ConverterPesoFonte(estilo.PesoFonte);
        var italico = estilo.Italico;
        var sublinhado = estilo.Sublinhado;
        var tachado = estilo.Tachado;
        var tamanho = estilo.TamanhoFonte;

        ChangeLinePart(inicio, fim, elemento =>
        {
            if (pincel != null)
                elemento.TextRunProperties.SetForegroundBrush(pincel);
            if (fundo != null)
                elemento.BackgroundBrush = fundo.Color.A == 0 ? null : fundo;

            if (tamanho.HasValue)
                elemento.TextRunProperties.SetFontRenderingEmSize(tamanho.Value);

            if (familia != null || peso.HasValue || italico.HasValue)
            {
                var tipoAtual = elemento.TextRunProperties.Typeface;
                var estiloFonte = italico.HasValue
                    ? (italico.Value ? FontStyles.Italic : FontStyles.Normal)
                    : tipoAtual.Style;

                elemento.TextRunProperties.SetTypeface(new Typeface(
                    familia ?? tipoAtual.FontFamily,
                    estiloFonte,
                    peso ?? tipoAtual.Weight,
                    tipoAtual.Stretch));
            }

            if (sublinhado is bool mostrarSublinhado)
                AplicarDecoracao(elemento.TextRunProperties, TextDecorations.Underline, mostrarSublinhado);
            if (tachado is bool mostrarTachado)
                AplicarDecoracao(elemento.TextRunProperties, TextDecorations.Strikethrough, mostrarTachado);
        });
    }

    private static void AplicarDecoracao(VisualLineElementTextRunProperties propriedades,
        TextDecorationCollection padrao, bool mostrar)
    {
        var local = padrao[0].Location;
        var atuais = propriedades.TextDecorations;
        if (mostrar)
        {
            if (atuais is null || !atuais.Any(item => item.Location == local))
                propriedades.SetTextDecorations(padrao);
            return;
        }

        if (atuais is null || !atuais.Any(item => item.Location == local))
            return;

        if (atuais.IsFrozen)
        {
            // No AvalonEdit, combinar uma coleção existente com uma vazia produz uma cópia mutável.
            propriedades.SetTextDecorations(DecoracoesVazias);
            atuais = propriedades.TextDecorations;
        }

        for (var i = atuais.Count - 1; i >= 0; i--)
            if (atuais[i].Location == local)
                atuais.RemoveAt(i);
    }

    private static TextDecorationCollection CriarDecoracoesVazias()
    {
        var decoracoes = new TextDecorationCollection();
        decoracoes.Freeze();
        return decoracoes;
    }
}
