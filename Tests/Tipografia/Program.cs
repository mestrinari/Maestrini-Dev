using System.Collections.Concurrent;
using MaestriniDev.Tipografia.Aplicacao.Coordenadores;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;

var testes = new (string Nome, Func<Task> Executar)[]
{
    ("validação e herança de estilos", () => ExecutarSincrono(ValidarEstilos)),
    ("regiões indisponíveis e margens", () => ExecutarSincrono(ValidarRegioes)),
    ("edição acima do limite invalida a análise ativa", ValidarLimite),
    ("somente a solicitação mais recente usa seu perfil isolado", ValidarFila),
    ("alterações visuais reaproveitam a análise e mudanças estruturais invalidam o resultado", ProfileInvalidationChecks.RunAsync),
    ("perfis JSON legados, validação e publicação", PerfilJsonChecks.RunAsync),
    ("composição de perfis por propriedade e precedência", ProfileCompositionChecks.RunAsync),
    ("categorias reconhecidas por linguagem e inclusão sem sobrescrita", () => ExecutarSincrono(LanguageCategoryChecks.Run)),
    ("composição vinculada e recuperação de referências", LinkedProfileChecks.RunAsync),
    ("perfis padrão por linguagem e compatibilidade C#", DefaultCSharpProfileChecks.RunAsync),
    ("precedência, cache e falhas isoladas de regras Regex", () => ExecutarSincrono(RegrasRegexChecks.Run)),
    ("inspeção de estilo mostra a origem de cada propriedade", () => ExecutarSincrono(StyleInspectionChecks.Run)),
    ("classificação Markdown e posições do texto-fonte", () => ExecutarSincrono(MarkdownChecks.Run)),
    ("classificação JSON e regras por região", () => ExecutarSincrono(JsonChecks.Run)),
    ("classificação CSS e regiões multilinha", () => ExecutarSincrono(CssChecks.Run)),
    ("classificação JavaScript e TypeScript durante edição", () => ExecutarSincrono(JavaScriptChecks.Run)),
    ("classificação de JSX e TSX com expressões, atributos e genéricos", () => ExecutarSincrono(JsxChecks.Run)),
    ("provedores especializados independentes da opção Roslyn", () => ExecutarSincrono(PreviewProviderChecks.Run))
};

foreach (var (nome, executar) in testes)
{
    await executar();
    Console.WriteLine($"OK: {nome}");
}

static Task ExecutarSincrono(Action teste)
{
    teste();
    return Task.CompletedTask;
}

static void ValidarEstilos()
{
    var estilo = new EstiloTipografico(corHex: " #aabbcc ", sublinhado: true);
    Verificar(estilo.CorHex == "#AABBCC", "A cor deve ser normalizada.");
    Verificar(Rejeita<ArgumentOutOfRangeException>(() => _ = estilo with { TamanhoFonte = -1 }), "O with deve rejeitar um tamanho inválido.");
    Verificar(Rejeita<ArgumentOutOfRangeException>(() => _ = new EstiloTipografico(tamanhoFonte: double.NaN)), "O construtor deve rejeitar NaN.");
    Verificar(Rejeita<ArgumentException>(() => _ = estilo with { CorHex = "azul" }), "O with deve validar a cor.");
    var mesclado = estilo.MesclarCom(new EstiloTipografico(sublinhado: false));
    Verificar(mesclado.Sublinhado == false && mesclado.CorHex == estilo.CorHex, "False deve sobrescrever true e preservar a cor herdada.");
    var decorado = new EstiloTipografico(sublinhado: true, corFundoHex: " #aabbccdd ", tachado: true);
    var sobreposto = decorado.MesclarCom(new(tachado: false));
    Verificar(sobreposto.CorFundoHex == "#AABBCCDD" && sobreposto.Sublinhado == true && sobreposto.Tachado == false,
        "As decorações devem herdar por propriedade e preservar a desativação explícita.");
    Verificar(decorado.MesclarCom(new(corFundoHex: "#00000000")).CorFundoHex == "#00000000"
        && Rejeita<ArgumentException>(() => _ = decorado with { CorFundoHex = "#00ZZ99" }),
        "O fundo transparente deve substituir o anterior e o fundo inválido deve ser recusado.");
}

static void ValidarRegioes()
{
    var motor = new MotorRegrasManuaisRegex();
    var perfil = CriarPerfil();
    perfil.AdicionarOuAtualizarRegraManual(new("codigo", "teste", "TODO", regiao: RegiaoCodigo.Codigo));
    var servico = new ServicoClassificacaoTipografia([], motor);
    Verificar(servico.Classificar(new("TODO", "Markdown", 1), perfil).Trechos.Count == 0, "Sem provedor, a regra de código deve ser ignorada.");
    Verificar(motor.Aplicar("TODO", "C#", perfil, []).Count == 1, "Uma análise sem comentários ou literais ainda deve aceitar a regra.");

    perfil.RemoverRegraManual("codigo");
    perfil.AdicionarOuAtualizarRegraManual(new("comentario", "teste", "TODO", regiao: RegiaoCodigo.Comentario, margemCaracteresAntes: int.MaxValue, margemCaracteresDepois: int.MaxValue));
    var regioes = new[] { new RegiaoSintatica(new IntervaloTexto(2, 6), RegiaoCodigo.Comentario) };
    var trecho = motor.Aplicar("ab TODO cd", "C#", perfil, regioes).Single();
    Verificar(trecho.Intervalo == regioes[0].Intervalo, "As margens devem parar no limite do comentário.");
}

static async Task ValidarLimite()
{
    using var classificador = new ClassificadorBloqueado();
    using var coordenador = CriarCoordenador(classificador);
    var versoes = new ConcurrentQueue<long>();
    var ultima = new TaskCompletionSource<ResultadoClassificacao>(TaskCreationOptions.RunContinuationsAsynchronously);
    coordenador.ClassificacaoAtualizada += (_, resultado) =>
    {
        versoes.Enqueue(resultado.Versao);
        if (resultado.Versao == 3)
            ultima.TrySetResult(resultado);
    };

    coordenador.SolicitarAtualizacao(new("a", "C#", 1), imediata: true);
    await classificador.Iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
    coordenador.SolicitarAtualizacao(new("acima", "C#", 2), imediata: true);
    var vazio = coordenador.UltimoResultado;
    Verificar(vazio.Versao == 2 && vazio.Trechos.Count == 0, "A revisão acima do limite deve publicar um resultado vazio.");
    Verificar(classificador.TokenPrimeiraAnalise.IsCancellationRequested, "A revisão acima do limite deve cancelar a análise ativa.");
    coordenador.SolicitarAtualizacao(new("b", "C#", 3), imediata: true);
    Verificar(!coordenador.EhResultadoAtual(vazio), "A UI deve poder identificar um resultado enfileirado que ficou obsoleto.");
    classificador.Liberar.Set();

    var resultadoAtual = await ultima.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Verificar(coordenador.EhResultadoAtual(resultadoAtual) && versoes.SequenceEqual(new long[] { 2, 3 }), "A classificação antiga não deve ser publicada.");
}

static async Task ValidarFila()
{
    using var classificador = new ClassificadorBloqueado();
    using var coordenador = CriarCoordenador(classificador);
    var ultimo = new TaskCompletionSource<ResultadoClassificacao>(TaskCreationOptions.RunContinuationsAsynchronously);
    coordenador.ClassificacaoAtualizada += (_, resultado) => ultimo.TrySetResult(resultado);

    coordenador.SolicitarAtualizacao(new("a", "C#", 1), imediata: true);
    await classificador.Iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
    coordenador.SolicitarAtualizacao(new("b", "C#", 2), imediata: true);
    var novoPerfil = CriarPerfil();
    novoPerfil.AtualizarInformacoes("Novo");
    coordenador.DefinirPerfil(novoPerfil, new("b", "cs", 2));
    novoPerfil.AtualizarInformacoes("Editado sem publicar");
    classificador.Liberar.Set();

    var resultado = await ultimo.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Verificar(resultado.Linguagem == "cs" && coordenador.EhResultadoAtual(resultado), "Somente a troca de perfil e linguagem mais recente é válida.");
    Verificar(classificador.Solicitacoes.SequenceEqual(new[] { ("a", "C#", "Inicial"), ("b", "cs", "Novo") }),
        "A fila deve descartar a revisão intermediária e preservar a cópia do perfil solicitada.");
}

static PerfilTipografia CriarPerfil() =>
    PerfilTipografia.CriarVazio("Inicial", usarAnaliseRoslyn: true)
        .AdicionarOuAtualizarCategoria(new("teste", "Teste"));

static CoordenadorTipografiaDocumento CriarCoordenador(IClassificadorCodigo classificador) =>
    new(new([classificador], new MotorRegrasManuaisRegex()), CriarPerfil(), new() { LimiteCaracteres = 4 });

static void Verificar(bool condicao, string mensagem)
{
    if (!condicao)
        throw new InvalidOperationException(mensagem);
}

static bool Rejeita<T>(Action acao) where T : Exception
{
    try { acao(); }
    catch (T) { return true; }
    return false;
}

sealed class ClassificadorBloqueado : IClassificadorCodigo, IDisposable
{
    public TaskCompletionSource Iniciou { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ManualResetEventSlim Liberar { get; } = new();
    public ConcurrentQueue<(string Texto, string Linguagem, string Perfil)> Solicitacoes { get; } = new();
    public CancellationToken TokenPrimeiraAnalise { get; private set; }

    public bool SuportaLinguagem(string linguagem) => true;

    public (IReadOnlyList<TrechoClassificado> Trechos, IReadOnlyList<RegiaoSintatica> Regioes) Classificar(
        string texto, string linguagem, PerfilTipografia perfil, CancellationToken cancelamento = default)
    {
        Solicitacoes.Enqueue((texto, linguagem, perfil.Nome));
        if (texto == "a")
        {
            TokenPrimeiraAnalise = cancelamento;
            Iniciou.TrySetResult();
            if (!Liberar.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("A análise de teste não foi liberada.");
        }

        return ([], []);
    }

    public void Dispose() => Liberar.Dispose();
}
