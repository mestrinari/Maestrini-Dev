using MaestriniDev.Tipografia.Aplicacao.Coordenadores;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

internal static class ProfileInvalidationChecks
{
    public static async Task RunAsync()
    {
        await ValidarAnaliseEmAndamento();
        await ValidarMudancasDePerfil();
    }

    private static async Task ValidarAnaliseEmAndamento()
    {
        using var classificador = new ClassificadorBloqueado();
        var perfil = PerfilTipografia.CriarVazio("Inicial").AdicionarOuAtualizarCategoria(new("base", "Base"));
        using var coordenador = new CoordenadorTipografiaDocumento(new([classificador], new MotorRegrasManuaisRegex()), perfil);
        var documento = new InstantaneoDocumento("a", "C#", 1);
        var terminou = new TaskCompletionSource<ResultadoClassificacao>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordenador.ClassificacaoAtualizada += (_, resultado) => terminou.TrySetResult(resultado);
        coordenador.SolicitarAtualizacao(documento, imediata: true);
        await classificador.Iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            perfil.DefinirEstiloPersonalizado("base", new(tamanhoFonte: 24, tachado: true));
            coordenador.DefinirPerfil(perfil, documento);
            Verificar(!classificador.TokenPrimeiraAnalise.IsCancellationRequested
                && coordenador.PerfilAtual.ObterEstiloEfetivo("base")?.TamanhoFonte == 24,
                "Uma atualização visual deve publicar o estilo sem cancelar a análise ativa.");
        }
        finally { classificador.Liberar.Set(); }

        var resultado = await terminou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Verificar(coordenador.EhResultadoAtual(resultado) && classificador.Solicitacoes.Count == 1,
            "A análise que já estava em andamento deve concluir uma única vez.");
    }

    private static async Task ValidarMudancasDePerfil()
    {
        var classificador = new ClassificadorTeste();
        var perfil = PerfilTipografia.CriarVazio("Inicial")
            .AdicionarOuAtualizarCategoria(new("base", "Base"))
            .AdicionarOuAtualizarCategoria(new("alternativa", "Alternativa"))
            .MapearElementoRoslyn(ElementoSintaticoCSharp.PalavraChave, "base")
            .AdicionarOuAtualizarRegraManual(new("regra", "alternativa", "TODO"));
        using var coordenador = new CoordenadorTipografiaDocumento(new([classificador], new MotorRegrasManuaisRegex()), perfil);
        var documento = new InstantaneoDocumento("class TODO", "C#", 1);
        var original = coordenador.ClassificarSincrono(documento);

        perfil.ObterCategoria("base")!.DefinirEstiloPadrao(new(familiaFonte: "Consolas", tamanhoFonte: 30, sublinhado: true));
        perfil.DefinirEstiloPersonalizado("base", new(corFundoHex: "#445566", tachado: true));
        perfil.AtualizarInformacoes("Outro nome", "Descrição");
        coordenador.DefinirPerfil(perfil, documento with { });
        coordenador.DefinirPerfil(perfil);
        Verificar(coordenador.EhResultadoAtual(original) && classificador.Total == 1
            && coordenador.PerfilAtual.ObterEstiloEfetivo("base") is { TamanhoFonte: 30, CorFundoHex: "#445566" },
            "Trocar tamanho, cor, decoração e metadados deve reaproveitar o resultado publicado.");

        var mapeado = await Reclassificar(() => perfil.MapearElementoRoslyn(ElementoSintaticoCSharp.PalavraChave, "alternativa"));
        Verificar(mapeado.Trechos[0].CategoriaId == new IdentificadorCategoria("alternativa"),
            "Remapear um elemento deve substituir a categoria classificada.");

        var priorizado = await Reclassificar(() => perfil.AdicionarOuAtualizarCategoria(new("alternativa", "Alternativa", prioridade: 90)));
        Verificar(priorizado.Trechos[0].Prioridade == 90, "A prioridade da categoria deve invalidar a análise.");

        var novaRegra = await Reclassificar(() => perfil.AdicionarOuAtualizarRegraManual(new("regra", "alternativa", "ausente")));
        Verificar(novaRegra.Trechos.Count == 1 && novaRegra.Trechos[0].Origem == OrigemClassificacao.RoslynSintatico,
            "Trocar o padrão da regra deve descartar a correspondência anterior.");

        var inativa = await Reclassificar(() => perfil.AdicionarOuAtualizarCategoria(new("alternativa", "Alternativa", ativa: false)));
        Verificar(inativa.Trechos.Count == 0 && classificador.Total == 5, "Desativar a categoria deve ocultar seus trechos.");

        var outroDocumento = documento with { Texto = "class Outra", Versao = 2 };
        var novaVersao = await Reclassificar(() => { }, outroDocumento);
        Verificar(novaVersao.Versao == 2 && classificador.Total == 6,
            "Uma revisão diferente deve reclassificar mesmo com um perfil equivalente.");

        async Task<ResultadoClassificacao> Reclassificar(Action alterar, InstantaneoDocumento? revisao = null)
        {
            var terminou = new TaskCompletionSource<ResultadoClassificacao>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Registrar(object? sender, ResultadoClassificacao resultado) => terminou.TrySetResult(resultado);
            coordenador.ClassificacaoAtualizada += Registrar;
            try
            {
                alterar();
                coordenador.DefinirPerfil(perfil, revisao ?? documento);
                return await terminou.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally { coordenador.ClassificacaoAtualizada -= Registrar; }
        }
    }

    private static void Verificar(bool condicao, string mensagem)
    {
        if (!condicao) throw new InvalidOperationException(mensagem);
    }

    private sealed class ClassificadorTeste : IClassificadorCodigo
    {
        public int Total { get; private set; }
        public bool SuportaLinguagem(string linguagem) => true;

        public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
            string texto, string linguagem, PerfilTipografia perfil, CancellationToken cancelamento)
        {
            Total++;
            var id = perfil.ResolverCategoriaParaElemento(ElementoSintaticoCSharp.PalavraChave);
            return id is { } categoria
                ? ([new(categoria, new IntervaloTexto(0, 5), OrigemClassificacao.RoslynSintatico,
                    perfil.ObterCategoria(categoria)!.Prioridade)], [])
                : ([], []);
        }
    }
}
