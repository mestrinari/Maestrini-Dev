using System.Windows;
using MaestriniDev.Nucleo.Olho;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private sealed record ChecagemIndicador(string Titulo, string Instrucao, EstadoAmostra Estado, int? Quadrante = null);

    private static readonly ChecagemIndicador[] Checagens =
    [
        new("Superior esquerdo", "Leve a ponta do indicador à parte superior esquerda da prévia. Confirme se o marcador acompanha a ponta.", EstadoAmostra.Valida, 0),
        new("Superior direito", "Leve a ponta do indicador à parte superior direita da prévia e confira o marcador.", EstadoAmostra.Valida, 1),
        new("Inferior esquerdo", "Leve a ponta do indicador à parte inferior esquerda da prévia e confira o marcador.", EstadoAmostra.Valida, 2),
        new("Inferior direito", "Leve a ponta do indicador à parte inferior direita da prévia e confira o marcador.", EstadoAmostra.Valida, 3),
        new("Mão inclinada", "Incline uma mão, mantendo o indicador visível. Confirme se o marcador continua na ponta do dedo.", EstadoAmostra.Valida),
        new("Retirada da mão", "Tire a mão do quadro. Confirme quando o marcador desaparecer.", EstadoAmostra.SemMao),
        new("Duas mãos", "Mostre as duas mãos separadas no quadro. Confirme quando aparecer a indicação de ambiguidade e o marcador sumir.", EstadoAmostra.Ambigua)
    ];

    private int _checagemIndicador;
    private long _inicioChecagem;
    private bool IndicadorConferido => _checagemIndicador == Checagens.Length;

    private void ConferirIndicador_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Fundo || !ContextoPreparado || _teste?.Ler().Estado != EstadoTesteFundoOlho.Aprovado)
            return;

        ReiniciarConferenciaIndicador();
        MostrarEtapa(Passo.Indicador);
        RepetirIndicador.Focus();
    }

    private void RepetirIndicador_Click(object sender, RoutedEventArgs args)
    {
        ReiniciarConferenciaIndicador();
        AtualizarTela();
    }

    private void ReiniciarConferenciaIndicador()
    {
        _checagemIndicador = 0;
        _inicioChecagem = _coordenador.InstanteAtual;
    }

    private bool Corresponde(ChecagemIndicador checagem, AmostraRastreamento? exibida)
    {
        if (exibida is not { } amostra || amostra.Estado != checagem.Estado)
            return false;

        if (checagem.Estado != EstadoAmostra.Valida)
            return true;

        if (amostra.Marcacao is not { } ponto)
            return false;

        var orientado = ponto.Orientar(_coordenador.Calibracao.Configuracao.Espelhada);
        int quadrante = (orientado.X >= .5 ? 1 : 0) + (orientado.Y >= .5 ? 2 : 0);
        return checagem.Quadrante is null || checagem.Quadrante == quadrante;
    }

    private void ConfirmarIndicador_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Indicador || !ContextoPreparado || IndicadorConferido)
            return;

        if (Corresponde(Checagens[_checagemIndicador], _coordenador.LerAmostraExibida(_inicioChecagem)))
        {
            _checagemIndicador++;
            _inicioChecagem = _coordenador.InstanteAtual;
        }

        AtualizarTela();
        if (IndicadorConferido)
            PrepararCantoSuperior.Focus();
    }

    private void AtualizarIndicador()
    {
        ProgressoIndicador.Text = $"{_checagemIndicador} de {Checagens.Length} conferências concluídas";
        ConfirmarIndicador.Visibility = IndicadorConferido ? Visibility.Collapsed : Visibility.Visible;
        if (IndicadorConferido)
        {
            TituloChecagem.Text = "Indicador conferido";
            InstrucaoIndicador.Text = "Prossiga para escolher o canto superior esquerdo da sua área de movimento.";
            EstadoIndicador.Text = "Cursor desativado.";
            return;
        }

        var checagem = Checagens[_checagemIndicador];
        var exibida = _coordenador.LerAmostraExibida(_inicioChecagem);
        bool corresponde = Corresponde(checagem, exibida);
        TituloChecagem.Text = checagem.Titulo;
        InstrucaoIndicador.Text = checagem.Instrucao;
        ConfirmarIndicador.IsEnabled = corresponde;
        EstadoIndicador.Text = exibida?.Estado switch
        {
            EstadoAmostra.Valida when !corresponde && checagem.Quadrante.HasValue => "Marcador fora do quadrante solicitado.",
            EstadoAmostra.Valida => "Indicador localizado.",
            EstadoAmostra.SemMao => "Nenhuma mão detectada.",
            EstadoAmostra.Ambigua => "Detecção ambígua · mais de uma mão.",
            EstadoAmostra.Falha => "Falha na análise. Aguarde uma nova leitura.",
            _ => "Aguardando uma nova leitura…"
        };
    }
}
