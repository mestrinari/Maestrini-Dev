using System.Windows;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private EnsaioEngateOlho? _engate;
    private static readonly string[] AcoesEngate =
    [
        "Ativar sem mão", "Avançar 5 s sem mão", "Ativar com mão",
        "Enviar amostra válida", "Retirar mão", "Avançar 500 ms",
        "Mostrar mão novamente", "Reativar controle simulado", "Enviar amostra válida"
    ];

    private void PrepararEngate_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Ensaio || _ensaio?.Concluido != true || !ContextoPreparado || !AreaPronta)
            return;

        ReiniciarEngate();
        LimparEnsaio();
        MostrarEtapa(Passo.Engate);
        AcaoEngate.Focus();
    }

    private void ReiniciarEngate()
    {
        var calibracao = _coordenador.Calibracao;
        _engate = new EnsaioEngateOlho(calibracao.Configuracao with { Area = calibracao.AreaProposta!.Value },
            calibracao.Monitor!.Limites);
    }

    private void AcaoEngate_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Engate || !ContextoPreparado)
            return;

        _engate?.Avancar();
        AtualizarTela();
        if (_engate?.Concluido == true)
            PrepararReal.Focus();
    }

    private void RepetirEngate_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Engate || !ContextoPreparado || !AreaPronta)
            return;

        ReiniciarEngate();
        AtualizarTela();
        AcaoEngate.Focus();
    }

    private void AtualizarEngate()
    {
        if (_engate is not { } ensaio)
            return;

        AcaoEngate.Visibility = ensaio.Concluido ? Visibility.Collapsed : Visibility.Visible;
        if (!ensaio.Concluido)
            AcaoEngate.Content = AcoesEngate[ensaio.Passo];
        ProgressoEngate.Text = $"{ensaio.Passo} de 9 verificações · {ensaio.Movimentos} movimentos simulados";
        EstadoEngate.Text = ensaio.Estado switch
        {
            EstadoCursorOlho.AguardandoMao => $"Aguardando mão · {ensaio.AmostrasEngate}/3 amostras válidas",
            EstadoCursorOlho.Ativo => "Controle simulado ativo",
            EstadoCursorOlho.Pausado => "Controle simulado pausado · emissão interrompida",
            _ => ensaio.Motivo switch
            {
                MotivoParadaCursorOlho.PrimeiroEngateExpirado => "Desativado · mão não engatou em 5 segundos",
                MotivoParadaCursorOlho.MaoPerdida => "Desativado · perda de rastreamento exige reativação",
                MotivoParadaCursorOlho.Manual => "Ensaio concluído · controle simulado desativado",
                _ => "Controle simulado desativado"
            }
        };
        InstrucaoEngate.Text = ensaio.Passo switch
        {
            0 => "Ative o controle simulado para começar o ensaio sem mão.",
            1 => "Avance cinco segundos no relógio da simulação e confira que nenhum movimento foi emitido.",
            2 => "Ative novamente para testar o engate com uma mão simulada.",
            3 => "Envie três amostras, uma por clique. O movimento começa na terceira.",
            4 => "Retire a mão simulada e confira a pausa imediata.",
            5 => "Avance 500 ms para encerrar a tolerância de perda.",
            6 => "Mostre a mão novamente e confira que o controle continua desativado.",
            7 => "Reative expressamente o controle simulado.",
            8 => "Envie três novas amostras para retomar. Ao completar o ensaio, o controle simulado será desligado.",
            _ => "Você pode repetir o ensaio ou prosseguir para o cursor real."
        };
    }
}
