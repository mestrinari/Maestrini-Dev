using MaestriniDev.Nucleo.Olho;

internal static class ControleCursorChecks
{
    private const long Sessao = 51;
    private static readonly ConfiguracaoOlho Opcoes = ConfiguracaoOlho.Padrao with { Espelhada = false };
    private static readonly LimitesMonitorOlho Monitor = new(-2560, 0, 2560, 1440);

    public static void Executar(Action<bool, string> check)
    {
        VerificarEngate(check);
        VerificarPerda(check);
        VerificarComandosPendentes(check);
        VerificarInterrupcoes(check);
    }

    public static async Task VerificarSubstituicaoAsync(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var rastreador = new RastreadorSimulado();
        using var cancelamento = new CancellationTokenSource();
        var pipeline = new PipelineQuadrosOlho(Sessao, relogio, rastreador, cancelamento.Token);
        try
        {
            pipeline.Receber(1, 1, 4, [0, 0, 0, 0], relogio.GetTimestamp());
            var primeira = await rastreador.AguardarAsync();
            relogio.Avancar(50);
            pipeline.Receber(1, 1, 4, [0, 0, 0, 0], relogio.GetTimestamp());
            primeira.Concluir(CenarioRastreio.Ambigua);
            var segunda = await rastreador.AguardarAsync();
            check(!pipeline.TentarExecutarSemInterrupcao(new IdentidadeQuadro(Sessao, 0, 0), () => true),
                "Uma interrupção chegada entre a leitura e a emissão bloqueia o comando pendente");
            relogio.Avancar(50);
            pipeline.Receber(1, 1, 4, [0, 0, 0, 0], relogio.GetTimestamp());
            segunda.Concluir();
            await rastreador.AguardarAsync();
            var previa = pipeline.RetirarPrevia(out var interrupcoes)!.Value;
            using (previa.Quadro)
            {
                check(previa.Amostra?.Estado == EstadoAmostra.Valida && interrupcoes.Desarme?.Estado == EstadoAmostra.Ambigua,
                    "O quadro válido mais novo substitui a prévia, mas preserva a ordem de desarme por ambiguidade");
            }
        }
        finally
        {
            pipeline.Invalidar();
            await cancelamento.CancelAsync();
            await pipeline.AnaliseEncerrada.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static void VerificarEngate(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var cursor = new ControleCursorOlho(relogio);
        check(cursor.Receber(Amostra(relogio, 1)) is null && cursor.Estado == EstadoCursorOlho.Desativado,
            "Amostras válidas antes da ativação não geram comando de cursor");
        check(!cursor.Armar(Sessao, 1, Opcoes, default), "Não é possível armar o cursor com um monitor inválido");
        relogio.Avancar(1);
        check(cursor.Armar(Sessao, 1, Opcoes, Monitor) && !cursor.Armar(Sessao, 1, Opcoes, Monitor),
            "Ativar arma uma única autorização e exige os parâmetros válidos");
        cursor.Receber(Amostra(relogio, 1));
        cursor.Receber(Amostra(relogio, 2, timestamp: 0));
        cursor.Receber(Amostra(relogio, 3, sessao: Sessao - 1));
        check(cursor.Receber(Amostra(relogio, 4)) is null && cursor.Receber(Amostra(relogio, 5)) is null,
            "Quadros anteriores à ativação e de outra sessão não contam entre as três amostras");
        var primeiro = cursor.Receber(Amostra(relogio, 6, ponto: new PontoOlho(.8, .8)));
        check(primeiro is { Destino: { X: -1, Y: 1439 } } && cursor.Consumir(primeiro.Value),
            "A terceira amostra faz o primeiro movimento pela posição absoluta calibrada");

        cursor.Desarmar(MotivoParadaCursorOlho.Manual);
        cursor.Armar(Sessao, 6, Opcoes, Monitor);
        relogio.Avancar(4999);
        cursor.VerificarPrazos();
        check(cursor.Estado == EstadoCursorOlho.AguardandoMao, "A ativação espera até o limite de cinco segundos");
        relogio.Avancar(1);
        cursor.VerificarPrazos();
        check(cursor.Estado == EstadoCursorOlho.Desativado && cursor.Motivo == MotivoParadaCursorOlho.PrimeiroEngateExpirado &&
            cursor.Receber(Amostra(relogio, 7)) is null, "O prazo inicial expira sem movimento e exige ativação manual");
    }

    private static void VerificarPerda(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var cursor = new ControleCursorOlho(relogio);
        Engatar(cursor, relogio);
        check(cursor.Receber(Amostra(relogio, 4, EstadoAmostra.SemMao)) is null && cursor.Estado == EstadoCursorOlho.Pausado,
            "A primeira amostra sem mão pausa imediatamente os comandos");

        relogio.Avancar(50);
        check(cursor.Receber(Amostra(relogio, 5)) is null && cursor.Receber(Amostra(relogio, 6)) is null &&
            cursor.Receber(Amostra(relogio, 6)) is null && cursor.Estado == EstadoCursorOlho.Pausado,
            "Retomar exige três amostras novas e uma sequência duplicada não conta");
        var recuperado = cursor.Receber(Amostra(relogio, 7, ponto: new PontoOlho(.2, .2)));
        check(recuperado is { Destino: { X: -2560, Y: 0 } } && cursor.Consumir(recuperado.Value),
            "A recuperação dentro da tolerância reinicia o filtro na posição absoluta");

        relogio.Avancar(150);
        cursor.VerificarPrazos();
        check(cursor.Estado == EstadoCursorOlho.Ativo, "A amostra permanece fresca aos 150 ms");
        relogio.Avancar(1);
        cursor.VerificarPrazos();
        check(cursor.Estado == EstadoCursorOlho.Pausado, "O watchdog pausa aos 151 ms mesmo sem novos eventos de vídeo");
        relogio.Avancar(348);
        cursor.VerificarPrazos();
        check(cursor.Estado == EstadoCursorOlho.Pausado, "A autorização pode ser recuperada até 499 ms sem amostra válida");
        relogio.Avancar(1);
        check(cursor.Receber(Amostra(relogio, 8)) is null && cursor.Estado == EstadoCursorOlho.Desativado &&
            cursor.Motivo == MotivoParadaCursorOlho.MaoPerdida, "Aos 500 ms a volta da mão exige nova ativação");
    }

    private static void VerificarComandosPendentes(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var cursor = new ControleCursorOlho(relogio);
        var pendente = Engatar(cursor, relogio);
        cursor.Desarmar(MotivoParadaCursorOlho.Atalho);
        check(!cursor.Consumir(pendente), "O atalho invalida um comando pronto antes da emissão");
        cursor.Armar(Sessao, 3, Opcoes, Monitor);
        check(!cursor.Consumir(pendente) && cursor.Receber(Amostra(relogio, 3)) is null,
            "Rearmar na mesma sessão não reaproveita comandos e quadros anteriores");

        cursor.Receber(Amostra(relogio, 4));
        cursor.Receber(Amostra(relogio, 5));
        var novamente = cursor.Receber(Amostra(relogio, 6))!.Value;
        relogio.Avancar(151);
        check(!cursor.Consumir(novamente) && cursor.Estado == EstadoCursorOlho.Pausado,
            "A checagem final impede um comando cuja amostra venceu entre mapear e mover");

        cursor.Desarmar(MotivoParadaCursorOlho.Manual);
        var novo = Engatar(cursor, relogio);
        check(cursor.Consumir(novo) && !cursor.Consumir(novo), "Um comando elegível só pode ser consumido uma vez");
    }

    private static void VerificarInterrupcoes(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var cursor = new ControleCursorOlho(relogio);
        var pendente = Engatar(cursor, relogio);
        cursor.ReceberInterrupcoes(new InterrupcoesRastreamentoOlho(Amostra(relogio, 4).Identidade, null));
        check(cursor.Estado == EstadoCursorOlho.Pausado && !cursor.Consumir(pendente) && cursor.Receber(Amostra(relogio, 5)) is null,
            "Uma amostra inválida substituída na prévia ainda interrompe o movimento e reinicia o engate");
        var ambigua = Amostra(relogio, 6, EstadoAmostra.Ambigua);
        cursor.ReceberInterrupcoes(new InterrupcoesRastreamentoOlho(Amostra(relogio, 7).Identidade, ambigua));
        check(cursor.Estado == EstadoCursorOlho.Desativado && cursor.Motivo == MotivoParadaCursorOlho.MaoAmbigua,
            "Ambiguidade desarma mesmo quando também há uma amostra posterior na prévia");

        cursor.Armar(Sessao, 7, Opcoes, Monitor);
        check(cursor.Receber(Amostra(relogio, 8, EstadoAmostra.Falha)) is null &&
            cursor.Estado == EstadoCursorOlho.Desativado && cursor.Motivo == MotivoParadaCursorOlho.FalhaRastreamento,
            "Falha do rastreador desarma mesmo antes do primeiro engate");
    }

    private static ComandoCursorOlho Engatar(ControleCursorOlho cursor, RelogioManualOlho relogio)
    {
        cursor.Armar(Sessao, 0, Opcoes, Monitor);
        cursor.Receber(Amostra(relogio, 1));
        cursor.Receber(Amostra(relogio, 2));
        return cursor.Receber(Amostra(relogio, 3)) ?? throw new InvalidOperationException("Controle não engatou.");
    }

    private static AmostraRastreamento Amostra(RelogioManualOlho relogio, long sequencia,
        EstadoAmostra estado = EstadoAmostra.Valida, long sessao = Sessao, long? timestamp = null, PontoOlho? ponto = null) =>
        new(new IdentidadeQuadro(sessao, sequencia, timestamp ?? relogio.GetTimestamp()), estado, ponto ?? new PontoOlho(.5, .5), .99);
}
