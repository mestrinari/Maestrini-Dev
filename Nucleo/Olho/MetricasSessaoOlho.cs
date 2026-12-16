namespace MaestriniDev.Nucleo.Olho;

internal sealed record ResumoSessaoOlho(double Segundos, double SegundosComMaoObservada, double SegundosCursorAtivo,
    long Recebidos, long EntradaSubstituida, long PreviaSubstituida, int PicoLocacoes, long Inferencias,
    long InferenciasComMao, long Validas, long SemMao, long Ambiguas, long Falhas, long ValidasComCursorAtivo,
    long Vencidas, long VencidasComCursorAtivo, long Emissoes, PercentisOlho InferenciaMs, PercentisOlho EmissaoMs,
    IReadOnlyDictionary<string, long> Transicoes, IReadOnlyDictionary<string, long> Erros);

internal readonly record struct PercentisOlho(int? P50, int? P95, int? P99);

internal sealed class MetricasSessaoOlho(TimeProvider relogio)
{
    private readonly object _sincronizacao = new();
    private readonly Histograma _inferencia = new();
    private readonly Histograma _emissao = new();
    private readonly Dictionary<string, long> _transicoes = new();
    private readonly Dictionary<string, long> _erros = new();
    private long _inicio = relogio.GetTimestamp();
    private long? _maoDesde;
    private long? _ativoDesde;
    private double _comMaoSegundos;
    private double _ativoSegundos;
    private long _recebidos, _entradaSubstituida, _previaSubstituida;
    private int _picoLocacoes;
    private long _analisesComMao, _validas, _semMao, _ambiguas, _falhas, _validasAtivo, _vencidas, _vencidasAtivo;

    public void Receber(bool substituiuEntrada, int locacoes)
    {
        lock (_sincronizacao)
        {
            _recebidos++;
            if (substituiuEntrada)
                _entradaSubstituida++;
            _picoLocacoes = Math.Max(_picoLocacoes, locacoes);
        }
    }

    public void SubstituirPrevia()
    {
        lock (_sincronizacao)
            _previaSubstituida++;
    }

    public bool Analisar(EstadoAmostra estado, long inicio, long fim, bool valida)
    {
        lock (_sincronizacao)
        {
            if (inicio < _inicio)
                return false;

            _inferencia.Adicionar(relogio.GetElapsedTime(inicio, fim));
            bool temMao = valida || estado == EstadoAmostra.Ambigua;
            if (temMao)
            {
                _analisesComMao++;
                _maoDesde ??= fim;
            }
            else if (_maoDesde is long desde)
            {
                _comMaoSegundos += relogio.GetElapsedTime(desde, fim).TotalSeconds;
                _maoDesde = null;
            }

            if (valida) _validas++;
            if (estado == EstadoAmostra.SemMao) _semMao++;
            if (estado == EstadoAmostra.Ambigua) _ambiguas++;
            if (estado == EstadoAmostra.Falha) _falhas++;

            bool elegivel = valida && _ativoDesde is not null;
            if (elegivel)
                _validasAtivo++;
            return elegivel;
        }
    }

    public void DescartarPorAtraso(long inicioAnalise, bool controleAtivo)
    {
        lock (_sincronizacao)
        {
            if (inicioAnalise < _inicio)
                return;

            _vencidas++;
            if (controleAtivo)
                _vencidasAtivo++;
        }
    }

    public void Mover(long recebidoEm, long emitidoEm)
    {
        lock (_sincronizacao)
        {
            if (recebidoEm >= _inicio)
                _emissao.Adicionar(relogio.GetElapsedTime(recebidoEm, emitidoEm));
        }
    }

    public void AlterarCursor(EstadoCursorOlho estado, MotivoParadaCursorOlho motivo)
    {
        lock (_sincronizacao)
        {
            long agora = relogio.GetTimestamp();
            if (estado == EstadoCursorOlho.Ativo)
                _ativoDesde ??= agora;
            else if (_ativoDesde is long desde)
            {
                _ativoSegundos += relogio.GetElapsedTime(desde, agora).TotalSeconds;
                _ativoDesde = null;
            }

            Somar(_transicoes, motivo == MotivoParadaCursorOlho.Nenhum ? estado.ToString() : $"{estado}/{motivo}");
        }
    }

    public void RegistrarErro(string origem, int codigo)
    {
        lock (_sincronizacao)
        {
            string chave = $"{origem}/0x{codigo:X8}";
            if (_erros.Count >= 15 && !_erros.ContainsKey(chave))
                chave = "Outros";
            Somar(_erros, chave);
        }
    }

    public void Reiniciar()
    {
        lock (_sincronizacao)
        {
            _inicio = relogio.GetTimestamp();
            if (_maoDesde.HasValue) _maoDesde = _inicio;
            if (_ativoDesde.HasValue) _ativoDesde = _inicio;
            _comMaoSegundos = _ativoSegundos = 0;
            _recebidos = _entradaSubstituida = _previaSubstituida = 0;
            _picoLocacoes = 0;
            _analisesComMao = _validas = _semMao = _ambiguas = _falhas = _validasAtivo = _vencidas = _vencidasAtivo = 0;
            _inferencia.Limpar();
            _emissao.Limpar();
            _transicoes.Clear();
            _erros.Clear();
        }
    }

    public ResumoSessaoOlho Ler()
    {
        lock (_sincronizacao)
        {
            long agora = relogio.GetTimestamp();
            double Desde(long? inicio) => inicio is long instante ? relogio.GetElapsedTime(instante, agora).TotalSeconds : 0;
            return new ResumoSessaoOlho(Desde(_inicio), _comMaoSegundos + Desde(_maoDesde), _ativoSegundos + Desde(_ativoDesde),
                _recebidos, _entradaSubstituida, _previaSubstituida, _picoLocacoes, _inferencia.Total, _analisesComMao,
                _validas, _semMao, _ambiguas, _falhas, _validasAtivo, _vencidas, _vencidasAtivo, _emissao.Total,
                _inferencia.Resumir(), _emissao.Resumir(), new Dictionary<string, long>(_transicoes), new Dictionary<string, long>(_erros));
        }
    }

    private static void Somar(Dictionary<string, long> contadores, string chave) =>
        contadores[chave] = contadores.GetValueOrDefault(chave) + 1;

    private sealed class Histograma
    {
        // Baldes de 1 ms. O último representa toda a cauda de 2 s ou mais.
        private readonly long[] _baldes = new long[2001];
        public long Total { get; private set; }

        public void Adicionar(TimeSpan duracao)
        {
            _baldes[(int)Math.Clamp(Math.Ceiling(duracao.TotalMilliseconds), 0, _baldes.Length - 1)]++;
            Total++;
        }

        public void Limpar()
        {
            Array.Clear(_baldes);
            Total = 0;
        }

        public PercentisOlho Resumir() => new(Percentil(0.50), Percentil(0.95), Percentil(0.99));

        private int? Percentil(double fracao)
        {
            if (Total == 0)
                return null;

            long alvo = (long)Math.Ceiling(Total * fracao);
            for (int i = 0; i < _baldes.Length; i++)
            {
                alvo -= _baldes[i];
                if (alvo <= 0)
                    return i;
            }

            return null;
        }
    }
}
