using System.Text.RegularExpressions;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class RegrasRegexChecks
{
    public static void Run()
    {
        var perfil = PerfilTipografia.CriarVazio("Regras");
        foreach (var id in new[] { "invalida", "parcial", "valida" })
            perfil.AdicionarOuAtualizarCategoria(new(id, id));
        perfil.AdicionarOuAtualizarRegraManual(new("regex-invalida", "invalida", "[", prioridade: 1));
        perfil.AdicionarOuAtualizarRegraManual(new("regex-expirada", "parcial", "um", prioridade: 2));
        perfil.AdicionarOuAtualizarRegraManual(new("regex-valida", "valida", "dois", prioridade: 3));
        var motor = new MotorRegrasManuaisRegex(Encontrar);
        var analise = motor.AplicarComDiagnosticos("um dois", "TXT", perfil, []);
        Verificar(analise.Trechos.Count == 1 && analise.Trechos[0].CategoriaId.Valor == "valida",
            "Uma regra inválida ou expirada não deve ocultar as regras válidas nem deixar um resultado parcial.");
        Verificar(analise.Diagnosticos.SequenceEqual([
            new("regex-expirada", MotivoDiagnosticoRegra.TempoLimiteDaRegra),
            new("regex-invalida", MotivoDiagnosticoRegra.ExpressaoInvalida)
        ]), "Uma regra inválida ou expirada deve informar seu ID e o motivo.");

        var resultado = new ResultadoClassificacao(1, "TXT",
            Enumerable.Range(0, 30).Select(indice => new TrechoClassificado($"regra-{indice}",
                new IntervaloTexto(0, 2), OrigemClassificacao.RegraManual, 50))
            .Prepend(new TrechoClassificado("prioridade-baixa", new IntervaloTexto(1, 1), OrigemClassificacao.RegraManual, 10))
            .Append(new TrechoClassificado("roslyn", new IntervaloTexto(0, 2), OrigemClassificacao.RoslynSintatico, 100)), []);
        var ordem = resultado.ObterTrechosNoIntervalo(0, 2).Select(trecho => trecho.CategoriaId.Valor);
        Verificar(ordem.SequenceEqual(new[] { "roslyn", "prioridade-baixa" }
            .Concat(Enumerable.Range(0, 30).Select(indice => $"regra-{indice}"))),
            "Empates de precedência devem preservar a ordem original, após Roslyn e prioridades menores.");

        var cache = new MotorRegrasManuaisRegex();
        var perfilCache = PerfilTipografia.CriarVazio("Cache");
        perfilCache.AdicionarOuAtualizarCategoria(new("texto", "Texto"));
        for (var indice = 0; indice < MotorRegrasManuaisRegex.LimiteCacheRegex + 4; indice++)
        {
            perfilCache.AdicionarOuAtualizarRegraManual(new("regra", "texto", $"v{indice}"));
            Verificar(cache.Aplicar($"v{indice}", "TXT", perfilCache, []).Count == 1, "A regra atual deve continuar aplicável.");
        }
        Verificar(cache.QuantidadeExpressoesEmCache == MotorRegrasManuaisRegex.LimiteCacheRegex,
            "Editar padrões repetidamente não deve fazer crescer o cache sem limite.");
        perfilCache.AdicionarOuAtualizarRegraManual(new("regra", "texto", "v0"));
        Verificar(cache.Aplicar("v0", "TXT", perfilCache, []).Count == 1, "Uma expressão removida do cache deve ser recriada.");
        VerificarOrcamento();
        VerificarDiagnosticosNoResultado();
    }

    private sealed class RelogioTeste : TimeProvider
    {
        private long _tempo;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _tempo;
        public void Avancar(TimeSpan duracao) => _tempo += duracao.Ticks;
    }

    private static void VerificarOrcamento()
    {
        var perfil = PerfilTipografia.CriarVazio("Orçamento");
        foreach (var id in new[] { "baixa", "media", "alta" })
            perfil.AdicionarOuAtualizarCategoria(new(id, id));
        perfil.AdicionarOuAtualizarRegraManual(new("baixa", "baixa", "a", prioridade: 10));
        perfil.AdicionarOuAtualizarRegraManual(new("media", "media", "b", prioridade: 20));
        perfil.AdicionarOuAtualizarRegraManual(new("alta", "alta", "c", prioridade: 30));
        var relogio = new RelogioTeste();
        var executadas = new List<string>();
        var resultado = new MotorRegrasManuaisRegex(EncontrarComAtraso, relogio).AplicarComDiagnosticos("a bb c", "TXT", perfil, []);
        Verificar(executadas.SequenceEqual(new[] { "c", "b" })
            && resultado.Trechos.Count == 1 && resultado.Trechos[0].CategoriaId.Valor == "alta"
            && resultado.Diagnosticos.Single() == new DiagnosticoRegraManual("media", MotivoDiagnosticoRegra.OrcamentoDaAnalise),
            "Orçamento esgotado deve preservar regras prioritárias completas e descartar a regra parcial.");

        IEnumerable<Match> EncontrarComAtraso(Regex regex, string texto)
        {
            var padrao = regex.ToString();
            executadas.Add(padrao);
            foreach (Match match in regex.Matches(texto))
            {
                yield return match;
                if (padrao == "b") relogio.Avancar(TimeSpan.FromMilliseconds(500));
            }
        }

        var repeticoes = new string('c', MotorRegrasManuaisRegex.LimiteTrechos + 1) + "a";
        var limitado = new MotorRegrasManuaisRegex(static (regex, texto) => regex.Matches(texto), new RelogioTeste())
            .AplicarComDiagnosticos(repeticoes, "TXT", perfil, []);
        Verificar(limitado.Trechos.Count == MotorRegrasManuaisRegex.LimiteTrechos
            && limitado.Trechos.All(trecho => trecho.CategoriaId.Valor == "alta")
            && limitado.Diagnosticos.Single() == new DiagnosticoRegraManual("alta", MotivoDiagnosticoRegra.LimiteDeTrechos),
            "O limite de resultados deve registrar a regra atual e priorizar as regras mais fortes.");

        using var cancelamento = new CancellationTokenSource();
        perfil.AdicionarOuAtualizarRegraManual(new("erro-antes-do-cancelamento", "alta", "[", prioridade: 40));
        var cancelado = new MotorRegrasManuaisRegex(EncontrarECancelar, new RelogioTeste())
            .AplicarComDiagnosticos("cc", "TXT", perfil, [], cancelamento.Token);
        Verificar(cancelado.Trechos.Count == 0 && cancelado.Diagnosticos.Count == 0, "Cancelar deve descartar todos os resultados da análise.");

        IEnumerable<Match> EncontrarECancelar(Regex regex, string texto)
        {
            foreach (Match match in regex.Matches(texto))
            {
                yield return match;
                cancelamento.Cancel();
            }
        }
    }

    private static void VerificarDiagnosticosNoResultado()
    {
        var perfil = PerfilTipografia.CriarVazio("Diagnósticos").AdicionarOuAtualizarCategoria(new("texto", "Texto"));
        perfil.AdicionarOuAtualizarRegraManual(new("comentario", "texto", "TODO", regiao: RegiaoCodigo.Comentario));
        perfil.AdicionarOuAtualizarRegraManual(new("grupo-ausente", "texto", "(TODO)", grupoCaptura: "ausente"));
        perfil.AdicionarOuAtualizarRegraManual(new("grupo-opcional", "texto", "(?<prefixo>FIX)?TODO", grupoCaptura: "prefixo"));
        perfil.AdicionarOuAtualizarRegraManual(new("valida", "texto", "TODO"));
        var resultado = new ServicoClassificacaoTipografia([], new MotorRegrasManuaisRegex())
            .Classificar(new("TODO", "TXT", 1), perfil);

        Verificar(resultado.Trechos.Single().RegraId == "valida", "A regra geral deve continuar válida.");
        Verificar(resultado.DiagnosticosRegras.SequenceEqual([
            new("comentario", MotivoDiagnosticoRegra.RegioesIndisponiveis),
            new("grupo-ausente", MotivoDiagnosticoRegra.GrupoCapturaInexistente)
        ]), "A prévia deve receber diagnósticos da região e da captura sem tratar grupo opcional vazio como erro.");
    }

    private static IEnumerable<Match> Encontrar(Regex regex, string texto)
    {
        foreach (Match match in regex.Matches(texto))
        {
            yield return match;
            if (regex.ToString() == "um") throw new RegexMatchTimeoutException();
        }
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
