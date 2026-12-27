using MaestriniDev.Nucleo.Olho;

internal static class CalibracaoChecks
{
    private const long Sessao = 15;
    private static readonly ConfiguracaoOlho SemSuavizar = ConfiguracaoOlho.Padrao with { Espelhada = false, SuavizacaoMs = 0 };

    public static void Executar(Action<bool, string> check)
    {
        VerificarMapeamentoAbsoluto(check);
        VerificarSuavizacao(check);
        VerificarZonaEBordas(check);
        VerificarRejeicoes(check);
        VerificarReinicio(check);
        VerificarCalibracao(check);
    }

    private static void VerificarMapeamentoAbsoluto(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var mapeador = new MapeadorPonteiroOlho(Sessao, relogio);
        LimitesMonitorOlho monitor = new(-2560, 0, 2560, 1440);
        PontoOlho[] pontos = [new(.2, .2), new(.8, .2), new(.2, .8), new(.8, .8)];
        PontoTelaOlho[] esperados = [new(-2560, 0), new(-1, 0), new(-2560, 1439), new(-1, 1439)];
        for (int i = 0; i < pontos.Length; i++)
            check(mapeador.Mapear(Amostra(relogio, i + 1, pontos[i]), SemSuavizar, monitor) == esperados[i],
                $"Canto ativo {i + 1} chega ao pixel exato no monitor com origem negativa");

        var centro = mapeador.Mapear(Amostra(relogio, 5, new(.5, .5)), SemSuavizar, monitor);
        check(centro is { } pixel && Math.Abs(pixel.X - (-1280.5)) <= 1 && Math.Abs(pixel.Y - 719.5) <= 1,
            "O centro é arredondado dentro de um pixel do centro físico");
        check(mapeador.Mapear(Amostra(relogio, 6, new(0, 1)), SemSuavizar, monitor) == new PontoTelaOlho(-2560, 1439),
            "Um ponto dentro da imagem e fora da área ativa satura nas bordas correspondentes");
        check(mapeador.Mapear(Amostra(relogio, 7, new(0, 1)), SemSuavizar with { Espelhada = true }, monitor) == new PontoTelaOlho(-1, 1439),
            "O espelhamento modifica apenas o eixo horizontal antes do mapeamento");
    }

    private static void VerificarSuavizacao(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var gradual = new MapeadorPonteiroOlho(Sessao, relogio);
        var direto = new MapeadorPonteiroOlho(Sessao, relogio);
        var config = SemSuavizar with { SuavizacaoMs = 55, ZonaMortaPx = 0 };
        LimitesMonitorOlho monitor = new(0, 0, 1001, 1001);
        var primeiro = Amostra(relogio, 1, new(.2, .2));
        check(gradual.Mapear(primeiro, config, monitor) == new PontoTelaOlho(0, 0), "O primeiro ponto inicializa o filtro pela posição absoluta");
        direto.Mapear(primeiro, config, monitor);
        relogio.Avancar(55);
        check(gradual.Mapear(Amostra(relogio, 2, new(.5, .5)), config, monitor) == new PontoTelaOlho(316, 316),
            "Após uma constante de 55 ms, a resposta exponencial atinge 63,2% do deslocamento");
        relogio.Avancar(55);
        var amostra = Amostra(relogio, 3, new(.5, .5));
        var doisPassos = gradual.Mapear(amostra, config, monitor);
        var umPasso = direto.Mapear(amostra, config, monitor);
        check(doisPassos == new PontoTelaOlho(432, 432) && doisPassos == umPasso,
            "A suavização equivale para o mesmo intervalo total mesmo com cadências distintas");
        check(gradual.Mapear(Amostra(relogio, 4, new(.8, .5)), config, monitor) == new PontoTelaOlho(1000, 432),
            "Alcançar uma borda fixa só o eixo correspondente mesmo sem incremento do relógio");
    }

    private static void VerificarZonaEBordas(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var mapeador = new MapeadorPonteiroOlho(Sessao, relogio);
        LimitesMonitorOlho monitor = new(0, 0, 101, 101);
        mapeador.Mapear(Amostra(relogio, 1, new(.50, .50)), SemSuavizar, monitor);
        check(mapeador.Mapear(Amostra(relogio, 2, new(.506, .50)), SemSuavizar, monitor) is null &&
              mapeador.UltimoDestino == new PontoTelaOlho(50, 50), "A zona morta compara pixels físicos com o último destino entregue");
        check(mapeador.Mapear(Amostra(relogio, 3, new(.512, .50)), SemSuavizar, monitor) == new PontoTelaOlho(52, 50),
            "O deslocamento de exatamente dois pixels ultrapassa a zona morta estrita");
        mapeador.Mapear(Amostra(relogio, 4, new(.794, .50)), SemSuavizar, monitor);
        check(mapeador.Mapear(Amostra(relogio, 5, new(.8, .50)), SemSuavizar, monitor) == new PontoTelaOlho(100, 50),
            "A nova borda é emitida mesmo a um pixel do destino anterior");
        check(mapeador.Mapear(Amostra(relogio, 6, new(.80, .506)), SemSuavizar, monitor) is null,
            "A borda já alcançada não libera pequenas oscilações no outro eixo");
        check(mapeador.Mapear(Amostra(relogio, 7, new(.8, .50)), SemSuavizar with { ZonaMortaPx = 0 }, monitor) == new PontoTelaOlho(100, 50) &&
              mapeador.Mapear(Amostra(relogio, 8, new(.8, .50)), SemSuavizar with { ZonaMortaPx = 0 }, monitor) is null,
            "A posição idêntica não é repetida mesmo com zona morta zero");
    }

    private static void VerificarRejeicoes(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var mapeador = new MapeadorPonteiroOlho(Sessao, relogio);
        LimitesMonitorOlho monitor = new(0, 0, 1001, 1001);
        var centro = new PontoOlho(.5, .5);
        relogio.Avancar(5);
        var aceita = Amostra(relogio, 3, centro);
        mapeador.Mapear(aceita, SemSuavizar, monitor);
        check(mapeador.Mapear(Amostra(relogio, 2, new(.2, .2)), SemSuavizar, monitor) is null &&
              mapeador.Mapear(aceita, SemSuavizar, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 4, new(.8, .8), Sessao - 1), SemSuavizar, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 4, centro, timestamp: 0), SemSuavizar, monitor) is null &&
              mapeador.UltimoDestino == new PontoTelaOlho(500, 500),
            "Sessão alheia, sequência atrasada, duplicata e timestamp regressivo são ignorados");

        relogio.Avancar(150);
        check(mapeador.Mapear(Amostra(relogio, 5, new(.2, .2), timestamp: aceita.Identidade.RecebidoEm), SemSuavizar, monitor) is not null,
            "O destino aceita uma amostra com exatamente 150 ms");
        relogio.Avancar(1);
        check(mapeador.Mapear(Amostra(relogio, 6, centro, timestamp: aceita.Identidade.RecebidoEm), SemSuavizar, monitor) is null &&
              mapeador.UltimoDestino is null, "Amostra acima de 150 ms limpa o destino previsto");
        check(mapeador.Mapear(Amostra(relogio, 7, centro, timestamp: relogio.GetTimestamp() + 1), SemSuavizar, monitor) is null,
            "Amostra com data futura não gera destino");

        check(mapeador.Mapear(Amostra(relogio, 8, new(double.NaN, .5)), SemSuavizar, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 9, new(1.1, .5)), SemSuavizar, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 10, new(.5, double.PositiveInfinity)), SemSuavizar, monitor) is null,
            "Coordenadas não finitas ou fora do quadro são rejeitadas");
        check(mapeador.Mapear(Amostra(relogio, 11, centro), SemSuavizar with { Area = new(.2, .2, .2, .8) }, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 12, centro), SemSuavizar, monitor with { Largura = 0 }) is null &&
              mapeador.Mapear(Amostra(relogio, 13, centro), SemSuavizar, monitor with { OrigemX = int.MaxValue }) is null &&
              mapeador.Mapear(Amostra(relogio, 14, centro), SemSuavizar with { SuavizacaoMs = double.NaN }, monitor) is null &&
              mapeador.Mapear(Amostra(relogio, 15, centro), SemSuavizar with { ZonaMortaPx = -1 }, monitor) is null,
            "Área degenerada, dimensões inválidas e opções de filtro inválidas são rejeitadas");
    }

    private static void VerificarReinicio(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var mapeador = new MapeadorPonteiroOlho(Sessao, relogio);
        var config = SemSuavizar with { SuavizacaoMs = 55 };
        LimitesMonitorOlho monitor = new(0, 0, 1001, 1001);
        mapeador.Mapear(Amostra(relogio, 1, new(.2, .2)), config, monitor);
        var semMao = new AmostraRastreamento(new IdentidadeQuadro(Sessao, 2, relogio.GetTimestamp()), EstadoAmostra.SemMao);
        mapeador.Mapear(semMao, config, monitor);
        check(mapeador.Mapear(Amostra(relogio, 3, new(.5, .5)), config, monitor) == new PontoTelaOlho(500, 500),
            "Retomar após perder a mão começa pela posição atual");
        check(mapeador.Mapear(Amostra(relogio, 4, new(.35, .5)), config, monitor with { OrigemX = -1000 }) == new PontoTelaOlho(-750, 500),
            "Trocar de monitor reinicia o filtro e usa a nova origem");
        var espelhado = config with { Espelhada = true };
        check(mapeador.Mapear(Amostra(relogio, 5, new(.35, .5)), espelhado, monitor) == new PontoTelaOlho(750, 500),
            "Trocar a orientação reinicia a suavização");
        var calibrado = espelhado with { Area = new(.3, .2, .7, .8) };
        check(mapeador.Mapear(Amostra(relogio, 6, new(.35, .5)), calibrado, monitor) == new PontoTelaOlho(875, 500),
            "Uma calibração nova mapeia a posição absoluta sem herdar o filtro anterior");
        relogio.Avancar(151);
        mapeador.Expirar();
        check(mapeador.UltimoDestino is null && mapeador.Mapear(Amostra(relogio, 7, new(.5, .5)), calibrado, monitor) == new PontoTelaOlho(500, 500),
            "Sem quadros novos, expirar o destino também reinicia a suavização");
        var outraSessao = new MapeadorPonteiroOlho(Sessao + 1, relogio);
        check(outraSessao.Mapear(Amostra(relogio, 1, new(.35, .35), Sessao + 1), config, monitor) == new PontoTelaOlho(250, 250),
            "Uma nova sessão aceita a sequência inicial e não herda a posição anterior");
    }

    private static void VerificarCalibracao(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        var calibrador = new CalibradorOlho(Sessao, relogio);
        long sequencia = 0;
        check(!calibrador.Iniciar(CantoCalibracaoOlho.InferiorDireito), "O canto inferior exige um canto superior da sessão atual");
        calibrador.Iniciar(CantoCalibracaoOlho.SuperiorEsquerdo);
        PontoOlho[] superior = [new(.99, .01), new(.75, .3), new(.76, .29), new(.74, .31), new(.4, .9)];
        var resultado = Coletar(superior);
        check(resultado.Resultado == ResultadoCalibracaoOlho.SuperiorRegistrado && calibrador.TemCantoSuperior,
            "Cinco amostras frescas ao chegar, com cadência de 20 Hz, registram o canto superior");

        calibrador.Iniciar(CantoCalibracaoOlho.InferiorDireito);
        resultado = Coletar([new(.95, .40), new(.95, .40), new(.95, .40), new(.95, .40), new(.95, .40)]);
        check(resultado.Resultado == ResultadoCalibracaoOlho.AreaInvalida && resultado.Area is null && calibrador.TemCantoSuperior,
            "Canto invertido ou área muito estreita é rejeitada e permite repetir o canto inferior");

        calibrador.Iniciar(CantoCalibracaoOlho.InferiorDireito);
        resultado = Coletar([new(.01, .01), new(.60, .45), new(.61, .47), new(.59, .43), new(.99, .99)]);
        check(resultado.Area is { } area && Math.Abs(area.Esquerda - .25) < 1e-12 && Math.Abs(area.Topo - .30) < 1e-12 &&
              Math.Abs(area.Direita - .40) < 1e-12 && Math.Abs(area.Base - .45) < 1e-12,
            "A mediana por eixo ignora extremos, usa a orientação espelhada e aceita amplitude exata de 0,15");

        calibrador.Iniciar(CantoCalibracaoOlho.SuperiorEsquerdo);
        long antigo = relogio.GetTimestamp();
        relogio.Avancar(151);
        calibrador.Receber(Amostra(relogio, ++sequencia, new(.75, .3), timestamp: antigo), true);
        calibrador.Receber(Amostra(relogio, ++sequencia, new(.75, .3), Sessao - 1), true);
        calibrador.Receber(Amostra(relogio, ++sequencia, new(double.NaN, .3)), true);
        var boa = Amostra(relogio, ++sequencia, new(.75, .3));
        calibrador.Receber(boa, true);
        calibrador.Receber(boa, true);
        check(calibrador.Quantidade == 1, "Sessão errada, atraso, coordenada inválida e duplicata não entram na mediana");
        relogio.Avancar(151);
        check(calibrador.Expirar() && calibrador.Quantidade == 0 && calibrador.Coletando == CantoCalibracaoOlho.SuperiorEsquerdo,
            "Uma pausa na chegada de amostras limpa a coleta incompleta e permite retomar");
        calibrador.Cancelar();
        check(calibrador.Coletando is null && !calibrador.TemCantoSuperior, "Cancelar limpa a coleta e os cantos provisórios");

        (ResultadoCalibracaoOlho Resultado, AreaAtivaOlho? Area) Coletar(IEnumerable<PontoOlho> pontos)
        {
            (ResultadoCalibracaoOlho Resultado, AreaAtivaOlho? Area) ultimo = default;
            foreach (var ponto in pontos)
            {
                relogio.Avancar(50);
                ultimo = calibrador.Receber(Amostra(relogio, ++sequencia, ponto), true);
            }

            return ultimo;
        }
    }

    private static AmostraRastreamento Amostra(TimeProvider relogio, long sequencia, PontoOlho ponto,
        long sessao = Sessao, long? timestamp = null) =>
        new(new IdentidadeQuadro(sessao, sequencia, timestamp ?? relogio.GetTimestamp()), EstadoAmostra.Valida, ponto, .99);
}
