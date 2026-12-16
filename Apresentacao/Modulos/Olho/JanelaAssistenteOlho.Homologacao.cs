using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Infraestrutura.Visao;
using MaestriniDev.Nucleo.Olho;
using Microsoft.Win32;

namespace MaestriniDev.Apresentacao.Modulos.Olho;

internal partial class JanelaAssistenteOlho
{
    private bool _areaAplicada;
    private int _alvosReais;
    private bool _atalhoHomologado;
    private long? _inicioHomologacao;
    private ResumoSessaoOlho? _metricasHomologacao;
    private bool _liberouCaptura;
    private static readonly string[] AlvosReais = ["Centro", "Superior esquerdo", "Superior direito", "Inferior esquerdo", "Inferior direito"];

    private void PrepararReal_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Engate || _engate?.Concluido != true || !ContextoPreparado || !AreaPronta ||
            _teste is not { } teste || !_coordenador.ConfirmarTesteFundo(teste))
            return;

        _resultado = teste.Ler();
        _coordenador.Calibracao.AplicarAreaProposta();
        _coletaCantoInferiorIniciada = false;
        _areaAplicada = true;
        _formatoHomologacao = _coordenador.Detalhe;
        MostrarEtapa(Passo.Real);
        AtivarReal.Focus();
    }

    private void AtivarReal_Click(object sender, RoutedEventArgs args)
    {
        if (_passo is not (Passo.Real or Passo.Homologacao) || !ContextoPreparado || !_areaAplicada)
            return;

        _coordenador.PermitirEnsaioReal(true);
        _coordenador.AtivarCursor();
        AtualizarTela();
    }

    private void PararReal_Click(object sender, RoutedEventArgs args) => _coordenador.PermitirEnsaioReal(false);

    private void MinimizarTeste_Click(object sender, RoutedEventArgs args)
    {
        if (_passo == Passo.Real && _alvosReais == 5 && _coordenador.CursorArmado)
            WindowState = WindowState.Minimized;
    }

    private void RegistrarDestinoReal(PontoTelaOlho destino)
    {
        if (_passo != Passo.Real || _alvosReais >= 5 || _coordenador.Calibracao.Monitor is not { } monitor)
            return;

        var m = monitor.Limites;
        double x = (double)destino.X - m.OrigemX, y = (double)destino.Y - m.OrigemY;
        bool centro = Math.Abs(x - (m.Largura - 1) / 2d) <= m.Largura * .04 && Math.Abs(y - (m.Altura - 1) / 2d) <= m.Altura * .04;
        bool atingiu = _alvosReais switch
        {
            0 => centro,
            1 => x == 0 && y == 0,
            2 => x == m.Largura - 1 && y == 0,
            3 => x == 0 && y == m.Altura - 1,
            _ => x == m.Largura - 1 && y == m.Altura - 1
        };
        if (atingiu)
            _alvosReais++;
    }

    private void RegistrarParadaReal(MotivoParadaCursorOlho motivo)
    {
        if (_passo != Passo.Real || motivo != MotivoParadaCursorOlho.Atalho || _alvosReais != 5 || WindowState != WindowState.Minimized)
            return;

        GetWindowThreadProcessId(GetForegroundWindow(), out uint processo);
        _atalhoHomologado = processo != 0 && processo != Environment.ProcessId;
    }

    private void IrHomologacao_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Real || !ContextoPreparado)
            return;
        _coordenador.PermitirEnsaioReal(false);
        MostrarEtapa(Passo.Homologacao);
    }

    private void IniciarHomologacao_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Homologacao || !ContextoPreparado)
            return;
        _coordenador.PermitirEnsaioReal(false);
        _coordenador.ReiniciarDiagnostico();
        _inicioHomologacao = _coordenador.InstanteAtual;
        _metricasHomologacao = null;
        _formatoHomologacao = _coordenador.Detalhe;
        AtivarReal_Click(sender, args);
    }

    private async void IrRevisao_Click(object sender, RoutedEventArgs args)
    {
        if (_passo != Passo.Homologacao)
            return;
        CapturarMetricasHomologacao();
        _coordenador.PermitirEnsaioReal(false);
        MostrarEtapa(Passo.Revisao);
        await _coordenador.PararAsync();
        _liberouCaptura = !_coordenador.Ocupado && _coordenador.Estado == EstadoCapturaOlho.Parada;
        AtualizarTela();
    }

    private void CapturarMetricasHomologacao()
    {
        if (_inicioHomologacao is not null && _metricasHomologacao is null)
            _metricasHomologacao = _coordenador.LerDiagnostico() ?? _coordenador.UltimoDiagnostico;
    }

    private void AtualizarHomologacao()
    {
        if (_passo == Passo.Real)
        {
            EstadoReal.Text = $"{_alvosReais}/5 alvos · {_coordenador.DetalheCursor}";
            AlvoReal.Text = _alvosReais < 5 ? AlvosReais[_alvosReais] : _atalhoHomologado
                ? "Atalho confirmado com outro aplicativo em foco." : "Ative, minimize e use Ctrl+Alt+Shift+F10 com outro aplicativo em foco.";
            IrHomologacao.Content = _atalhoHomologado ? "Homologar condições de uso" : "Continuar com verificações pendentes";
        }
        if (_passo == Passo.Homologacao)
        {
            if (!ContextoPreparado)
                _coordenador.PermitirEnsaioReal(false);
            double segundos = _inicioHomologacao is long inicio ? _coordenador.Relogio.GetElapsedTime(inicio).TotalSeconds : 0;
            if (segundos >= 300 && _metricasHomologacao is null)
            {
                CapturarMetricasHomologacao();
                _coordenador.PermitirEnsaioReal(false);
            }
            EstadoHomologacao.Text = $"{Math.Min(300, segundos):0}/300 s · {_coordenador.DetalheCursor}";
            ResultadoMetricas.Text = DescreverMetricas();
        }
        if (_passo == Passo.Revisao)
            ResumoFinal.Text = $"Cursor desativado · captura {(_liberouCaptura ? "liberada" : "encerrando ou com falha")}\n" +
                $"Alvos reais {_alvosReais}/5 · atalho {(_atalhoHomologado ? "confirmado" : "pendente")}\n{DescreverMetricas()}\n" +
                "Revise os cenários abaixo. Após concluir, reabra o Olho para conferir o estado inicial e a webcam.";
    }

    private string DescreverMetricas()
    {
        if (_metricasHomologacao is not { } m)
            return "Medição de cinco minutos pendente.";
        double? taxa = m.SegundosComMaoObservada > 0 ? m.InferenciasComMao / m.SegundosComMaoObservada : null;
        double? atraso = m.ValidasComCursorAtivo > 0 ? 100d * m.VencidasComCursorAtivo / m.ValidasComCursorAtivo : null;
        return $"{m.Segundos:0.0} s · inferência com mão {taxa:0.00}/s (meta ≥10) · emissão p95 {m.EmissaoMs.P95} ms (meta ≤150) · " +
            $"atraso {atraso:0.00}% (meta ≤5) · {m.Emissoes} emissões. Campos vazios indicam dados insuficientes.";
    }

    private object RelatorioAssistente() => new
    {
        GeradoEm = DateTimeOffset.Now, Versao = typeof(JanelaOlho).Assembly.GetName().Version?.ToString(),
        Camera = _olho.SeletorCamera.Text, Formato = _formatoHomologacao, Monitor = _coordenador.Calibracao.Monitor,
        Configuracao = _coordenador.Calibracao.Configuracao, Modelos = ManifestoOnnxOlho.Ler(),
        Fundo = _resultado, AlvosReais = _alvosReais, Atalho = _atalhoHomologado, Metricas = _metricasHomologacao,
        Metas = AvaliarMetas(),
        CapturaLiberada = _liberouCaptura,
        Cenarios = new { LuzBaixa = LuzBaixa.Text, MaoInclinada = MaoInclinada.Text, SegundoPlano = SegundoPlano.Text,
            Desconexao = Desconexao.Text, DpiMisto = DpiMisto.Text, SegundaExecucao = SegundaExecucao.Text },
        Pendencia = "Confirmar segunda execução, liberação física da webcam e cenários marcados como pendentes."
    };

    private object AvaliarMetas()
    {
        var m = _metricasHomologacao;
        return new
        {
            SessaoCompleta = m is { Segundos: >= 300 },
            InferenciasPorSegundo = m is { SegundosComMaoObservada: > 0 } ? (bool?)(m.InferenciasComMao / m.SegundosComMaoObservada >= 10) : null,
            EmissaoP95 = m?.EmissaoMs.P95 is int p95 ? (bool?)(p95 <= 150) : null,
            DescartePorAtraso = m is { ValidasComCursorAtivo: > 0 } ? (bool?)(100d * m.VencidasComCursorAtivo / m.ValidasComCursorAtivo <= 5) : null
        };
    }

    private string _formatoHomologacao = "";
    internal string GerarRelatorioJson() => JsonSerializer.Serialize(RelatorioAssistente(), new JsonSerializerOptions { WriteIndented = true });
    private void ExportarRelatorio_Click(object sender, RoutedEventArgs args)
    {
        var dialogo = new SaveFileDialog { Filter = "Relatório JSON (*.json)|*.json", FileName = "Olho-calibracao.json" };
        if (dialogo.ShowDialog(this) != true)
            return;
        try
        {
            File.WriteAllText(dialogo.FileName, GerarRelatorioJson());
            EstadoExportacao.Text = "Relatório exportado.";
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            EstadoExportacao.Text = $"Não foi possível exportar. {erro.Message}";
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processo);
}
