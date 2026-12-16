using System.Diagnostics;
using System.IO;
using System.Numerics;
using MaestriniDev.Nucleo.Olho;
using Microsoft.ML.OnnxRuntime;

namespace MaestriniDev.Infraestrutura.Visao;

internal sealed class RastreadorMaoOnnx : IRastreadorMao, IDisposable
{
    internal const float EscoreMinimoPalma = 0.50f;
    internal const float LimiarNmsPalma = 0.30f;
    internal const float EscoreMinimoMao = 0.80f;
    private const int ValoresPorPalma = 18;
    private const int IndiceIndicador = 8;
    private static readonly Vector2[] Ancoras = CriarAncoras();

    private readonly ModeloOnnxOlho _palma;
    private readonly ModeloOnnxOlho _mao;
    private readonly RunOptions _execucao = new();
    private bool _descartado;

    private RastreadorMaoOnnx(ModeloOnnxOlho palma, ModeloOnnxOlho mao)
    {
        _palma = palma;
        _mao = mao;
    }

    internal static string PastaModelos => Path.Combine(AppContext.BaseDirectory, "assets", "Modelos", "Olho");

    public static async Task<IRastreadorMao> PrepararAsync(CancellationToken cancelamento) =>
        await Task.Run(() => Abrir(PastaModelos, cancelamento), cancelamento).ConfigureAwait(false);

    internal static RastreadorMaoOnnx Abrir(string diretorio, CancellationToken cancelamento = default)
    {
        cancelamento.ThrowIfCancellationRequested();
        var inicio = Stopwatch.GetTimestamp();
        var manifesto = ManifestoOnnxOlho.Ler();
        var versao = OrtEnv.Instance().GetVersionString();
        if (versao != manifesto.OnnxRuntime)
            throw new InvalidDataException($"ONNX Runtime {versao} incompatível. Versão esperada: {manifesto.OnnxRuntime}.");

        using var opcoes = new SessionOptions
        {
            IntraOpNumThreads = 4,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
        };
        opcoes.AppendExecutionProvider_CPU(1);

        ModeloOnnxOlho? palma = null;
        ModeloOnnxOlho? mao = null;
        RastreadorMaoOnnx? rastreador = null;
        try
        {
            palma = ModeloOnnxOlho.Abrir(diretorio, manifesto.Palma, opcoes);
            cancelamento.ThrowIfCancellationRequested();
            mao = ModeloOnnxOlho.Abrir(diretorio, manifesto.Mao, opcoes);
            rastreador = new RastreadorMaoOnnx(palma, mao);
            rastreador.Aquecer(cancelamento);
            Trace.TraceInformation("Olho: ONNX Runtime CPU {0}, revisão {1}, modelos verificados e aquecidos em {2:0} ms.",
                versao, manifesto.Revisao, Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
            return rastreador;
        }
        catch
        {
            if (rastreador is not null)
                rastreador.Dispose();
            else
            {
                mao?.Dispose();
                palma?.Dispose();
            }

            throw;
        }
    }

    private void Aquecer(CancellationToken cancelamento)
    {
        cancelamento.ThrowIfCancellationRequested();
        using (_palma.Executar(_execucao)) { }
        cancelamento.ThrowIfCancellationRequested();
        using (_mao.Executar(_execucao)) { }
        cancelamento.ThrowIfCancellationRequested();
    }

    public ValueTask<AmostraRastreamento> RastrearAsync(QuadroCamera quadro, CancellationToken cancelamento)
    {
        ObjectDisposedException.ThrowIf(_descartado, this);
        cancelamento.ThrowIfCancellationRequested();
        var imagem = new ImagemRastreamentoOlho(quadro);
        var ajuste = PreparoImagemOlho.PrepararPalma(imagem, _palma.Entrada);
        using var deteccoes = _palma.Executar(_execucao);
        cancelamento.ThrowIfCancellationRequested();
        var regressoes = deteccoes.First().GetTensorDataAsSpan<float>();
        var logits = deteccoes.ElementAt(1).GetTensorDataAsSpan<float>();
        var candidatas = SelecionarPalmas(regressoes, logits, ajuste);

        Span<Vector2> pontos = stackalloc Vector2[7];
        int maosPresentes = 0;
        PontoOlho? ponta = null;
        float escoreMao = 0;
        foreach (var palma in candidatas)
        {
            cancelamento.ThrowIfCancellationRequested();
            var regressao = regressoes.Slice(palma.IndiceAncora * ValoresPorPalma, ValoresPorPalma);
            Vector2 ancora = Ancoras[palma.IndiceAncora];
            for (int i = 0; i < pontos.Length; i++)
                pontos[i] = ajuste.ParaImagem(ancora + new Vector2(regressao[4 + 2 * i], regressao[5 + 2 * i]));

            if (PreparoImagemOlho.PrepararMao(imagem, palma.Caixa, pontos, _mao.Entrada) is not { } recorte)
                continue;

            using var resultado = _mao.Executar(_execucao);
            cancelamento.ThrowIfCancellationRequested();
            float presenca = resultado.ElementAt(1).GetTensorDataAsSpan<float>()[0];
            if (presenca is not (>= EscoreMinimoMao and <= 1))
                continue;

            if (++maosPresentes == 2)
                return ValueTask.FromResult(new AmostraRastreamento(quadro.Identidade, EstadoAmostra.Ambigua));

            var marcasImagem = resultado.First().GetTensorDataAsSpan<float>();
            var indicador = new Vector2(marcasImagem[IndiceIndicador * 3], marcasImagem[IndiceIndicador * 3 + 1]);
            ponta = imagem.Normalizar(recorte.DesfazerRotacao(recorte.ParaRotacionado(indicador)));
            escoreMao = presenca;
        }

        return ValueTask.FromResult(ponta is { } ponto
            ? new AmostraRastreamento(quadro.Identidade, EstadoAmostra.Valida, ponto, escoreMao)
            : new AmostraRastreamento(quadro.Identidade, EstadoAmostra.SemMao));
    }

    private static CandidataPalma[] SelecionarPalmas(ReadOnlySpan<float> regressoes, ReadOnlySpan<float> logits, AjustePalmaOlho ajuste)
    {
        var candidatas = new List<CandidataPalma>();
        for (int i = 0; i < logits.Length; i++)
        {
            float escore = 1 / (1 + MathF.Exp(-logits[i]));
            if (escore is not (>= EscoreMinimoPalma and <= 1))
                continue;

            var regressao = regressoes.Slice(i * ValoresPorPalma, ValoresPorPalma);
            // Os parâmetros da caixa e os sete pontos são deslocamentos em pixels do tensor de 192 × 192.
            bool finita = true;
            foreach (float valor in regressao)
                finita &= float.IsFinite(valor);
            if (!finita)
                continue;

            Vector2 centro = Ancoras[i] + new Vector2(regressao[0], regressao[1]);
            var meiaCaixa = new Vector2(regressao[2], regressao[3]) / 2;
            var caixa = new CaixaOlho(ajuste.ParaImagem(centro - meiaCaixa), ajuste.ParaImagem(centro + meiaCaixa));
            if (float.IsFinite(caixa.Area) && caixa.Area > 0)
                candidatas.Add(new CandidataPalma(i, caixa, escore));
        }

        if (candidatas.Count == 0)
            return [];

        candidatas.Sort((a, b) =>
        {
            int porEscore = b.Escore.CompareTo(a.Escore);
            return porEscore != 0 ? porEscore : a.IndiceAncora.CompareTo(b.IndiceAncora);
        });

        // Apenas as duas melhores sobreviventes são necessárias para decidir entre uma ou duas mãos.
        var primeira = candidatas[0];
        for (int i = 1; i < candidatas.Count; i++)
        {
            if (IntersecaoSobreUniao(primeira.Caixa, candidatas[i].Caixa) <= LimiarNmsPalma)
                return [primeira, candidatas[i]];
        }

        return [primeira];
    }

    internal static float IntersecaoSobreUniao(CaixaOlho a, CaixaOlho b)
    {
        var intersecao = new CaixaOlho(Vector2.Max(a.Min, b.Min), Vector2.Min(a.Max, b.Max));
        return intersecao.Area / (a.Area + b.Area - intersecao.Area);
    }

    private static Vector2[] CriarAncoras()
    {
        var ancoras = new List<Vector2>(2016);
        foreach (var (grade, repeticoes) in new[] { (24, 2), (12, 6) })
        for (int y = 0; y < grade; y++)
        for (int x = 0; x < grade; x++)
        for (int repeticao = 0; repeticao < repeticoes; repeticao++)
            ancoras.Add(new Vector2(x + 0.5f, y + 0.5f) * ((float)PreparoImagemOlho.LadoPalma / grade));

        return [.. ancoras];
    }

    public void Dispose()
    {
        if (_descartado)
            return;
        _descartado = true;
        _execucao.Dispose();
        _mao.Dispose();
        _palma.Dispose();
    }

    private readonly record struct CandidataPalma(int IndiceAncora, CaixaOlho Caixa, float Escore);
}
