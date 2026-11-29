using System.Text.RegularExpressions;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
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
        var trechos = motor.Aplicar("um dois", "TXT", perfil, []);
        Verificar(trechos.Count == 1 && trechos[0].CategoriaId.Valor == "valida",
            "Uma regra inválida ou expirada não deve ocultar as regras válidas nem deixar um resultado parcial.");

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
