using System.Windows;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private bool _coletaCantoSuperiorIniciada;
    private bool CantoAssistenteCapturado => _coletaCantoSuperiorIniciada && _coordenador.Calibracao.TemCantoSuperior;

    private void PrepararCantoSuperior_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Indicador || !IndicadorConferido || !ContextoPreparado)
            return;

        MostrarEtapa(Passo.CantoSuperior);
        CapturarCantoAssistente.Focus();
    }

    private void CapturarCantoAssistente_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.CantoSuperior || !ContextoPreparado || !_coordenador.RastreamentoAtivo)
            return;

        _coordenador.Calibracao.CapturarCanto(CantoCalibracaoOlho.SuperiorEsquerdo, _coordenador.InstanteAtual);
        _coletaCantoSuperiorIniciada = true;
        AtualizarTela();
    }

    private void AtualizarCantoSuperior()
    {
        var calibracao = _coordenador.Calibracao;
        int total = CalibradorOlho.PontosPorCanto;
        int coletadas = CantoAssistenteCapturado ? total : _coletaCantoSuperiorIniciada ? calibracao.AmostrasCanto : 0;
        ProgressoCantoSuperior.Text = $"{coletadas} de {total} amostras válidas";
        BarraCantoSuperior.Value = coletadas;
        CapturarCantoAssistente.IsEnabled = _coordenador.RastreamentoAtivo;
        CapturarCantoAssistente.Content = _coletaCantoSuperiorIniciada ? "Repetir captura" : "Capturar canto";
        EstadoCantoSuperior.Text = CantoAssistenteCapturado
            ? "Canto capturado. Confira o quadrado na prévia e prossiga ou repita a captura."
            : _coletaCantoSuperiorIniciada ? "Mantenha o indicador no ponto escolhido até completar a coleta."
            : "Quando o marcador estiver na posição desejada, selecione Capturar canto.";
        _olho.MostrarCantoAssistente(CantoAssistenteCapturado ? calibracao.CantoSuperior : null);
    }

    private void LimparCantoAssistente()
    {
        if (_coletaCantoSuperiorIniciada)
            _coordenador.Calibracao.CancelarColeta();

        _coletaCantoSuperiorIniciada = false;
        _olho.MostrarCantoAssistente(null);
    }
}
