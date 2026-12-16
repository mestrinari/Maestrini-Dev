namespace MaestriniDev.Nucleo.Olho;

internal sealed class MapeadorPonteiroOlho(long sessaoId, TimeProvider relogio)
{
    private long _ultimaSequencia;
    private long? _ultimoRecebimento;
    private (ConfiguracaoOlho Configuracao, LimitesMonitorOlho Monitor)? _parametros;
    private (PontoOlho Ponto, long RecebidoEm)? _filtro;

    public PontoTelaOlho? UltimoDestino { get; private set; }

    public PontoTelaOlho? Mapear(AmostraRastreamento amostra, ConfiguracaoOlho configuracao, LimitesMonitorOlho monitor)
    {
        var id = amostra.Identidade;
        if (id.SessaoId != sessaoId || id.Sequencia <= _ultimaSequencia || id.RecebidoEm < _ultimoRecebimento)
            return null;

        _ultimaSequencia = id.Sequencia;
        if (!ConfiguracaoOlho.AmostraFresca(relogio, id.RecebidoEm) || amostra.Marcacao is not { } ponto ||
            !configuracao.Valida || !monitor.Valido)
        {
            Pausar();
            return null;
        }

        _ultimoRecebimento = id.RecebidoEm;
        if (_parametros != (configuracao, monitor))
        {
            Pausar();
            _parametros = (configuracao, monitor);
        }

        Expirar();

        var orientado = ponto.Orientar(configuracao.Espelhada);
        var area = configuracao.Area;
        var bruto = new PontoOlho(Math.Clamp((orientado.X - area.Esquerda) / area.Largura, 0, 1),
            Math.Clamp((orientado.Y - area.Topo) / area.Altura, 0, 1));
        var filtrado = bruto;
        if (_filtro is { } anterior && configuracao.SuavizacaoMs > 0)
        {
            double deltaMs = relogio.GetElapsedTime(anterior.RecebidoEm, id.RecebidoEm).TotalMilliseconds;
            double alfa = 1 - Math.Exp(-deltaMs / configuracao.SuavizacaoMs);
            filtrado = new PontoOlho(Filtrar(anterior.Ponto.X, bruto.X, alfa), Filtrar(anterior.Ponto.Y, bruto.Y, alfa));
        }

        _filtro = (filtrado, id.RecebidoEm);
        var destino = new PontoTelaOlho(monitor.OrigemX + Arredondar(filtrado.X, monitor.Largura),
            monitor.OrigemY + Arredondar(filtrado.Y, monitor.Altura));
        if (UltimoDestino is { } ultimo)
        {
            if (destino == ultimo)
                return null;

            bool novaBorda = (NaBorda(bruto.X) && destino.X != ultimo.X) || (NaBorda(bruto.Y) && destino.Y != ultimo.Y);
            double dx = (double)destino.X - ultimo.X;
            double dy = (double)destino.Y - ultimo.Y;
            if (!novaBorda && dx * dx + dy * dy < configuracao.ZonaMortaPx * configuracao.ZonaMortaPx)
                return null;
        }

        UltimoDestino = destino;
        return destino;
    }

    public void Pausar()
    {
        _filtro = null;
        UltimoDestino = null;
    }

    public void Expirar()
    {
        if (_filtro is { } anterior && !ConfiguracaoOlho.AmostraFresca(relogio, anterior.RecebidoEm))
            Pausar();
    }

    private static int Arredondar(double eixo, int extensao) => (int)Math.Round(eixo * (extensao - 1), MidpointRounding.AwayFromZero);
    private static bool NaBorda(double eixo) => eixo is 0 or 1;
    private static double Filtrar(double anterior, double bruto, double alfa) => NaBorda(bruto) ? bruto : anterior + alfa * (bruto - anterior);
}
