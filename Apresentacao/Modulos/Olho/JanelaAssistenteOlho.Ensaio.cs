using System.Windows;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private static readonly string[] NomesAlvos =
    [
        "Centro", "Canto superior esquerdo", "Canto superior direito", "Canto inferior esquerdo", "Canto inferior direito",
        "Borda esquerda", "Borda direita", "Borda superior", "Borda inferior", "Estabilidade no centro"
    ];

    private EnsaioPonteiroOlho? _ensaio;

    private void EnsaiarArea_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.CantoInferior || !PrepararEnsaio())
            return;

        MostrarEtapa(Passo.Ensaio);
        RepetirEnsaio.Focus();
    }

    private void RepetirEnsaio_Click(object sender, RoutedEventArgs args)
    {
        if (_passo == Passo.Ensaio && PrepararEnsaio())
            AtualizarTela();
    }

    private bool PrepararEnsaio()
    {
        var calibracao = _coordenador.Calibracao;
        if (!ContextoPreparado || !AreaPronta || calibracao.AreaProposta is not { } area ||
            calibracao.Monitor is not { Limites: { Largura: > 1, Altura: > 1 } limites })
            return false;

        _ensaio = new EnsaioPonteiroOlho(_coordenador.Relogio, calibracao.Configuracao with { Area = area }, limites);
        return true;
    }

    private void ReceberAmostraEnsaio(AmostraRastreamento? amostra)
    {
        if (_passo != Passo.Ensaio || !ContextoPreparado || _ensaio is not { } ensaio)
            return;

        bool concluido = ensaio.Concluido;
        ensaio.Receber(amostra);
        AtualizarEnsaio();
        if (!concluido && ensaio.Concluido)
        {
            PrepararEngate.Visibility = Visibility.Visible;
            PrepararEngate.Focus();
        }
    }

    private void AtualizarEnsaio()
    {
        if (_ensaio is not { } ensaio)
            return;

        _olho.MostrarEnsaioAssistente(ensaio.Cursor, ensaio.Alvo);
        ProgressoEnsaio.Text = $"{ensaio.Concluidas} de {EnsaioPonteiroOlho.Total} verificações";
        TituloAlvoEnsaio.Text = ensaio.Concluido ? "Ensaio completo" : NomesAlvos[ensaio.Concluidas];
        BarraEstabilidade.Visibility = ensaio.EmEstabilidade ? Visibility.Visible : Visibility.Collapsed;
        BarraEstabilidade.Value = ensaio.EstavelPor.TotalSeconds;
        var instrucao = ensaio.Concluido ? "Prossiga para o ensaio simulado de engate e parada."
            : ensaio.EmEstabilidade ? "Mantenha o ponto azul estável no alvo por um segundo."
            : ensaio.Concluidas is >= 5 and <= 8 ? "Passe com o indicador além da borda indicada. Se ela coincidir com a borda do vídeo, alcance o limite do quadro."
            : "Leve o ponto azul até o alvo.";
        EstadoEnsaio.Text = !ensaio.Concluido && ensaio.Cursor is null ? $"Aguardando o indicador. {instrucao}" : instrucao;
    }

    private void LimparEnsaio()
    {
        _ensaio = null;
        _olho.MostrarEnsaioAssistente(null, null);
    }
}
