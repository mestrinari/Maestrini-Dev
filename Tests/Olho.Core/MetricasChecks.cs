using MaestriniDev.Nucleo.Olho;

internal static class MetricasChecks
{
    public static void Executar(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var metricas = new MetricasSessaoOlho(relogio);
        metricas.Receber(false, 1);
        metricas.Receber(true, 3);
        metricas.SubstituirPrevia();
        var inicial = metricas.Ler();
        check(inicial is { Recebidos: 2, EntradaSubstituida: 1, PreviaSubstituida: 1, PicoLocacoes: 3,
            InferenciaMs.P95: null, EmissaoMs.P95: null }, "Métricas sem análises nem emissão preservam percentis ausentes e distinguem os descartes");

        var inicio = relogio.GetTimestamp();
        metricas.AlterarCursor(EstadoCursorOlho.Ativo, MotivoParadaCursorOlho.Nenhum);
        relogio.Avancar(10);
        bool elegivel = metricas.Analisar(EstadoAmostra.Valida, inicio, relogio.GetTimestamp(), true);
        relogio.Avancar(35);
        metricas.Mover(inicio, relogio.GetTimestamp());
        var segunda = relogio.GetTimestamp();
        relogio.Avancar(160);
        metricas.Analisar(EstadoAmostra.Valida, segunda, relogio.GetTimestamp(), true);
        metricas.DescartarPorAtraso(segunda, elegivel);
        metricas.AlterarCursor(EstadoCursorOlho.Pausado, MotivoParadaCursorOlho.AmostraVencida);
        metricas.RegistrarErro("CursorWin32", 5);
        relogio.Avancar(10);
        metricas.Analisar(EstadoAmostra.SemMao, segunda, relogio.GetTimestamp(), false);
        var resumo = metricas.Ler();
        check(resumo is { Inferencias: 3, InferenciasComMao: 2, ValidasComCursorAtivo: 2, Vencidas: 1,
            VencidasComCursorAtivo: 1, Emissoes: 1, InferenciaMs.P95: 170, EmissaoMs.P95: 45 },
            "A latência de emissão parte do recebimento e a fração de atraso usa somente as válidas com cursor ativo");
        check(resumo.SegundosCursorAtivo == 0.205 && resumo.SegundosComMaoObservada == 0.205 &&
            resumo.Transicoes.GetValueOrDefault("Pausado/AmostraVencida") == 1 && resumo.Erros.GetValueOrDefault("CursorWin32/0x00000005") == 1,
            "Métricas registram tempo ativo, presença observada, motivo da pausa e código Win32");

        metricas.Reiniciar();
        metricas.Analisar(EstadoAmostra.Valida, inicio, relogio.GetTimestamp(), true);
        metricas.DescartarPorAtraso(inicio, true);
        metricas.Mover(inicio, relogio.GetTimestamp());
        check(metricas.Ler() is { Recebidos: 0, Inferencias: 0, Vencidas: 0, Emissoes: 0, Erros.Count: 0 },
            "A janela de medição reinicia os agregados e exclui análises e movimentos anteriores");
    }
}
