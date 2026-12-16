namespace MaestriniDev.Nucleo.Olho;

internal enum EstadoTesteFundoOlho { EmAndamento, Aprovado, Revisar, Inconclusivo, Interrompido }
internal enum ObservacaoFundoOlho { Pendente, HaviaMao, SemMao, Incerta }

internal readonly record struct OcorrenciaFundoOlho(TimeSpan Instante, EstadoAmostra Estado, ObservacaoFundoOlho Observacao);

internal sealed record ResultadoTesteFundoOlho(TimeSpan Decorrido, int Analisados, int Marcacoes, int Ambiguidades,
    int Falhas, EstadoTesteFundoOlho Estado, IReadOnlyList<OcorrenciaFundoOlho> Ocorrencias);

internal sealed class TesteFundoOlho(TimeProvider relogio)
{
    public static readonly TimeSpan Duracao = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan TempoSemAnalise = TimeSpan.FromSeconds(2);

    private readonly object _sincronizacao = new();
    private readonly long _inicio = relogio.GetTimestamp();
    private readonly List<OcorrenciaFundoOlho> _ocorrencias = [];
    private int _analisados, _marcacoes, _ambiguidades, _falhas;
    private long? _ultimaAnalise;
    private EstadoAmostra? _ultimaDeteccao;
    private bool _houveLacuna;
    private TimeSpan? _interrompidoEm;

    public void Registrar(IdentidadeQuadro quadro, AmostraRastreamento amostra)
    {
        lock (_sincronizacao)
        {
            long agora = relogio.GetTimestamp();
            var decorrido = relogio.GetElapsedTime(_inicio, agora);
            if (_interrompidoEm.HasValue || decorrido >= Duracao || quadro.RecebidoEm < _inicio)
                return;

            var intervalo = relogio.GetElapsedTime(_ultimaAnalise ?? _inicio, agora);
            _houveLacuna |= intervalo >= TempoSemAnalise;
            _ultimaAnalise = agora;
            _analisados++;
            if (amostra.Identidade != quadro || amostra.Estado == EstadoAmostra.Falha ||
                (amostra.Estado == EstadoAmostra.Valida && amostra.Marcacao is null))
            {
                _falhas++;
                _ultimaDeteccao = null;
                return;
            }

            if (amostra.Marcacao is not null)
                _marcacoes++;
            else if (amostra.Estado == EstadoAmostra.Ambigua)
                _ambiguidades++;
            else
            {
                _ultimaDeteccao = null;
                return;
            }

            if (_ultimaDeteccao != amostra.Estado || intervalo >= ConfiguracaoOlho.IdadeMaximaAmostra)
                _ocorrencias.Add(new OcorrenciaFundoOlho(decorrido, amostra.Estado, ObservacaoFundoOlho.Pendente));
            _ultimaDeteccao = amostra.Estado;
        }
    }

    public void Classificar(int indice, ObservacaoFundoOlho observacao)
    {
        lock (_sincronizacao)
        {
            if ((uint)indice < (uint)_ocorrencias.Count && !_interrompidoEm.HasValue)
                _ocorrencias[indice] = _ocorrencias[indice] with { Observacao = observacao };
        }
    }

    public void Interromper()
    {
        lock (_sincronizacao)
        {
            var decorrido = relogio.GetElapsedTime(_inicio);
            if (decorrido < Duracao)
                _interrompidoEm ??= decorrido;
        }
    }

    public ResultadoTesteFundoOlho Ler()
    {
        lock (_sincronizacao)
        {
            var decorrido = _interrompidoEm ?? relogio.GetElapsedTime(_inicio);
            var estado = EstadoTesteFundoOlho.EmAndamento;
            if (_interrompidoEm.HasValue)
                estado = EstadoTesteFundoOlho.Interrompido;
            else if (decorrido >= Duracao)
            {
                decorrido = Duracao;
                var ultima = _ultimaAnalise is long instante ? relogio.GetElapsedTime(_inicio, instante) : TimeSpan.Zero;
                estado = _houveLacuna || Duracao - ultima >= TempoSemAnalise || _falhas > 0
                    ? EstadoTesteFundoOlho.Inconclusivo
                    : _ocorrencias.Count == 0 ? EstadoTesteFundoOlho.Aprovado : EstadoTesteFundoOlho.Revisar;
            }

            return new ResultadoTesteFundoOlho(decorrido, _analisados, _marcacoes, _ambiguidades, _falhas,
                estado, _ocorrencias.ToArray());
        }
    }
}
