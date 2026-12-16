using System.Windows;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private bool _coletaCantoInferiorIniciada;
    private bool AreaPronta => _coletaCantoInferiorIniciada && _coordenador.Calibracao.AreaProposta is { Valida: true };

    private void PrepararCantoInferior_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.CantoSuperior || !CantoAssistenteCapturado || !ContextoPreparado)
            return;

        MostrarEtapa(Passo.CantoInferior);
        CapturarCantoInferiorAssistente.Focus();
    }

    private void CapturarCantoInferiorAssistente_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.CantoInferior || !CantoAssistenteCapturado || !ContextoPreparado || !_coordenador.RastreamentoAtivo)
            return;

        _coordenador.Calibracao.CapturarCanto(CantoCalibracaoOlho.InferiorDireito, _coordenador.InstanteAtual, revisarArea: true);
        _coletaCantoInferiorIniciada = true;
        AtualizarTela();
    }

    private void AtualizarCantoInferior()
    {
        var calibracao = _coordenador.Calibracao;
        bool invalida = _coletaCantoInferiorIniciada && calibracao.PropostaInvalida;
        int total = CalibradorOlho.PontosPorCanto;
        int coletadas = AreaPronta || invalida ? total : _coletaCantoInferiorIniciada ? calibracao.AmostrasCanto : 0;
        ProgressoCantoInferior.Text = $"{coletadas} de {total} amostras válidas";
        BarraCantoInferior.Value = coletadas;
        CapturarCantoInferiorAssistente.IsEnabled = _coordenador.RastreamentoAtivo && CantoAssistenteCapturado;
        CapturarCantoInferiorAssistente.Content = _coletaCantoInferiorIniciada ? "Repetir captura" : "Capturar canto";
        EstadoCantoInferior.Text = AreaPronta ? "Confira o retângulo na prévia. Ensaie a área ou repita a captura."
            : invalida ? "Escolha um ponto abaixo e à direita do primeiro canto. A área precisa ter pelo menos 15% da largura e da altura do quadro."
            : _coletaCantoInferiorIniciada ? "Mantenha o indicador no ponto escolhido até completar a coleta."
            : "Quando o marcador estiver na posição desejada, selecione Capturar canto.";
        _olho.MostrarAreaAssistente(calibracao.AreaProposta);
    }

    private void LimparRevisaoArea()
    {
        if (_coletaCantoInferiorIniciada)
            _coordenador.Calibracao.CancelarRevisaoArea();

        _coletaCantoInferiorIniciada = false;
        _olho.MostrarAreaAssistente(null);
    }
}
