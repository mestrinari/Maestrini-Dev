using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class StyleInspectionChecks
{
    public static void Run()
    {
        const string source = "TODO z";
        var profile = PerfilTipografia.CriarVazio("Inspeção")
            .AdicionarOuAtualizarCategoria(new(PerfilTipografia.IdCategoriaTextoComum, "Texto comum",
                estiloPadrao: new(tamanhoFonte: 14, sublinhado: true, corFundoHex: "#FFFF00")))
            .AdicionarOuAtualizarCategoria(new("sintaxe", "Sintaxe", estiloPadrao: new(familiaFonte: "Consolas")))
            .AdicionarOuAtualizarCategoria(new("marcador", "Marcador", estiloPadrao: new(corHex: "#112233")))
            .DefinirEstiloPersonalizado("marcador", new(corHex: "#445566"))
            .AdicionarOuAtualizarCategoria(new("peso", "Peso", estiloPadrao:
                new(pesoFonte: "Bold", sublinhado: false, corFundoHex: "#00000000")))
            .AdicionarOuAtualizarRegraManual(new("primeiro", "marcador", "TODO", prioridade: 20))
            .AdicionarOuAtualizarRegraManual(new("segundo", "marcador", "TODO", prioridade: 20))
            .AdicionarOuAtualizarRegraManual(new("reforco", "peso", "TODO", prioridade: 30));
        var matches = new MotorRegrasManuaisRegex().Aplicar(source, "C#", profile, []);
        var syntax = new TrechoClassificado("sintaxe", new(0, 4), OrigemClassificacao.RoslynSintatico, 999);
        var result = new ResultadoClassificacao(1, "C#", matches.Append(syntax), []);
        var inspection = InspecaoEstiloTipografico.Gerar(profile, result, 1);
        Verificar(inspection.Contribuicoes.Select(item => item.CategoriaId.Valor)
            .SequenceEqual([PerfilTipografia.IdCategoriaTextoComum, "sintaxe", "marcador", "marcador", "peso"]),
            "A inspeção deve reproduzir a ordem de aplicação usada no editor.");
        Verificar(Obter(inspection, "Cor do texto") is { Valor: "#445566", Fonte.RegraId: "segundo" }
            && Obter(inspection, "Peso") is { Valor: "Bold", Fonte.RegraId: "reforco" }
            && Obter(inspection, "Família") is { Valor: "Consolas", Fonte.Origem: OrigemClassificacao.RoslynSintatico },
            "Uma regra superior pode alterar uma propriedade e preservar as contribuições das camadas anteriores.");
        Verificar(Obter(inspection, "Sublinhado") is { Valor: false, Fonte.RegraId: "reforco" }
            && Obter(inspection, "Cor de fundo") is { Valor: "#00000000", Fonte.RegraId: "reforco" }
            && Obter(inspection, "Tamanho") is { Valor: 14d, Fonte.Origem: OrigemClassificacao.Base },
            "Desativações, transparência explícita e estilos herdados devem aparecer no diagnóstico.");
        Verificar(Obter(inspection, "Itálico") is { Valor: null, Fonte: null },
            "Uma propriedade ausente deve ser identificada como padrão do editor.");
        var outside = InspecaoEstiloTipografico.Gerar(profile, result, 4);
        Verificar(outside.Contribuicoes.Single().Origem == OrigemClassificacao.Base,
            "O primeiro caractere depois do final de uma regra não deve recebê-la.");
    }

    private static PropriedadeInspecionada Obter(InspecaoEstiloTipografico inspecao, string nome) =>
        inspecao.Propriedades.Single(item => item.Nome == nome);

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }
}
