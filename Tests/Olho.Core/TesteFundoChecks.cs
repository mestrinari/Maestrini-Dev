using MaestriniDev.Nucleo.Olho;

internal static class TesteFundoChecks
{
    public static void Executar(Action<bool, string> check)
    {
        var relogio = new RelogioManualOlho();
        relogio.Avancar(500);
        var teste = new TesteFundoOlho(relogio);
        long sequencia = 0;

        void Registrar(CenarioRastreio cenario, long? recebidoEm = null)
        {
            var identidade = new IdentidadeQuadro(1, ++sequencia, recebidoEm ?? relogio.GetTimestamp());
            teste.Registrar(identidade, RastreadorSimulado.Gerar(identidade, cenario));
        }

        void ObservarPor(int segundos)
        {
            for (int i = 0; i < segundos; i++)
            {
                relogio.Avancar(1000);
                Registrar(CenarioRastreio.SemMao);
            }
        }

        Registrar(CenarioRastreio.Centro, recebidoEm: 0);
        check(teste.Ler() is { Analisados: 0, Ocorrencias.Count: 0 }, "Fundo: quadro recebido antes do início fica fora da observação");
        relogio.Avancar(50);
        Registrar(CenarioRastreio.Centro);
        relogio.Avancar(50);
        Registrar(CenarioRastreio.Centro);
        relogio.Avancar(50);
        Registrar(CenarioRastreio.SemMao);
        relogio.Avancar(50);
        Registrar(CenarioRastreio.Ambigua);
        teste.Classificar(0, ObservacaoFundoOlho.SemMao);
        teste.Classificar(1, ObservacaoFundoOlho.Incerta);
        var registrado = teste.Ler();
        check(registrado is { Analisados: 4, Marcacoes: 2, Ambiguidades: 1, Ocorrencias.Count: 2 } &&
            registrado.Ocorrencias[0] is { Estado: EstadoAmostra.Valida, Observacao: ObservacaoFundoOlho.SemMao } primeira &&
            primeira.Instante == TimeSpan.FromMilliseconds(50) && registrado.Ocorrencias[1].Observacao == ObservacaoFundoOlho.Incerta,
            "Fundo: marcações consecutivas compartilham uma ocorrência com horário e a revisão não altera as contagens");
        ObservarPor(119);
        relogio.Avancar(800);
        check(teste.Ler().Estado == EstadoTesteFundoOlho.Revisar, "Fundo: detecção ou ambiguidade impede aprovação da observação");

        teste = new TesteFundoOlho(relogio);
        ObservarPor(119);
        relogio.Avancar(999);
        check(teste.Ler().Estado == EstadoTesteFundoOlho.EmAndamento, "Fundo: ainda faltando 1 ms, o teste permanece em andamento");
        relogio.Avancar(1);
        Registrar(CenarioRastreio.Centro);
        check(teste.Ler() is { Estado: EstadoTesteFundoOlho.Aprovado, Analisados: 119, Marcacoes: 0 },
            "Fundo: em 120 segundos a observação limpa aprova e exclui uma inferência no limite final");

        teste = new TesteFundoOlho(relogio);
        relogio.Avancar(2000);
        ObservarPor(118);
        check(teste.Ler().Estado == EstadoTesteFundoOlho.Inconclusivo,
            "Fundo: um intervalo sem análise impede aprovação, mesmo com quadros sem mão depois");

        teste = new TesteFundoOlho(relogio);
        var id = new IdentidadeQuadro(1, ++sequencia, relogio.GetTimestamp());
        teste.Registrar(id, new AmostraRastreamento(id, EstadoAmostra.Falha));
        ObservarPor(120);
        check(teste.Ler() is { Estado: EstadoTesteFundoOlho.Inconclusivo, Falhas: 1 },
            "Fundo: falha de inferência fica registrada e impede aprovação");

        teste = new TesteFundoOlho(relogio);
        relogio.Avancar(300);
        teste.Interromper();
        ObservarPor(120);
        check(teste.Ler() is { Estado: EstadoTesteFundoOlho.Interrompido, Analisados: 0 } cancelado &&
            cancelado.Decorrido == TimeSpan.FromMilliseconds(300), "Fundo: cancelar congela o progresso e descarta resultados tardios");
    }
}
