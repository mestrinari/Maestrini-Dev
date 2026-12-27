using MaestriniDev.Nucleo.Olho;

internal static class EnsaioPonteiroChecks
{
    internal static void Executar(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var configuracao = ConfiguracaoOlho.Padrao with { Area = new(0, 0, 1, 1), Espelhada = false, SuavizacaoMs = 0 };
        var ensaio = new EnsaioPonteiroOlho(relogio, configuracao, new LimitesMonitorOlho(-1920, -1080, 1920, 1080));
        long sequencia = 0;

        void Enviar(double x, double y)
        {
            relogio.Avancar(50);
            ensaio.Receber(new AmostraRastreamento(new IdentidadeQuadro(1, ++sequencia, relogio.GetTimestamp()),
                EstadoAmostra.Valida, new PontoOlho(x, y), .99));
        }

        foreach (var (x, y) in new[] { (.5, .5), (0d, 0d), (1d, 0d), (0d, 1d), (1d, 1d), (0d, .5), (1d, .5), (.5, 0d), (.5, 1d) })
            Enviar(x, y);
        check(ensaio is { Concluidas: 9, EmEstabilidade: true }, "Ensaio: área de quadro inteiro aceita o limite físico do vídeo nas quatro bordas");

        for (int i = 0; i < 18; i++)
            Enviar(.5, .5);
        Enviar(.52, .5);
        check(!ensaio.Concluido && ensaio.EstavelPor == TimeSpan.Zero,
            "Ensaio: deslocamento excessivo dentro do alvo central reinicia o tempo de estabilidade");
        for (int i = 0; i < 20; i++)
            Enviar(.52, .5);
        check(ensaio.Concluido, "Ensaio: volta a concluir após um segundo contínuo de estabilidade");
    }
}
