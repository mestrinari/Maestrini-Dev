using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace MaestriniDev.Services;

public sealed class ClipboardCacheService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int LimiteItensNaoFixados = 60;
    private const string FormatoColagemDoHistorico = "MaestriniDev.Clipboard.HistoryPaste";
    private const string FormatoExcluirDoMonitoramento = "ExcludeClipboardContentFromMonitorProcessing";
    private const string FormatoPermissaoDeHistorico = "CanIncludeInClipboardHistory";

    private static readonly Lazy<ClipboardCacheService> _instance = new(() => new ClipboardCacheService(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev")));
    public static ClipboardCacheService Instance => _instance.Value;
    internal static bool IsInstanceCreated => _instance.IsValueCreated;

    private readonly List<ClipboardCacheItem> _itens = new();
    private List<ClipboardSavePack> _saves = new();
    private readonly object _sync = new();
    private readonly object _saveWrites = new();
    private readonly ClipboardJsonFile<List<ClipboardCacheItem>> _cacheFile;
    private readonly ClipboardJsonFile<List<ClipboardSavePack>> _savesFile;
    private readonly ClipboardHistoryWriter _historyWriter;
    private readonly ClipboardCapturePreference _capturePreference;

    private HwndSource? _hwndSource;
    private ClipboardCaptureQueue? _capture;
    private volatile bool _disposed;

    public event Action? CacheAlterado;
    public event Action? SavesAlterados;
    public event Action? AvisoPersistenciaAlterado;
    internal event Action? EstadoCapturaAlterado;
    internal bool CapturaPausada => _capturePreference.IsPaused;
    internal bool PausaPendente => _capturePreference.PausePending;
    internal bool CapturaAtiva => _hwndSource is not null;

    internal ClipboardCacheService(string folder, Action? beforeSavesReplace = null)
    {
        _cacheFile = new(Path.Combine(folder, "clipboard-cache.json"), "histórico do Clipboard", ClipboardJsonStorage.ValidItems);
        _savesFile = new(Path.Combine(folder, "clipboard-saves.json"), "conjuntos do Clipboard",
            saves => saves.All(ClipboardJsonStorage.ValidPack)) { BeforeReplace = beforeSavesReplace };
        _capturePreference = new(Path.Combine(folder, "clipboard-capture-paused.json"));
        CarregarDoDisco();
        _historyWriter = new(_cacheFile, () => AvisoPersistenciaAlterado?.Invoke());
    }

    public string? AvisoPersistencia
    {
        get
        {
            lock (_sync)
            {
                var avisos = string.Join(" ", new[] { _capturePreference.Warning, _cacheFile.Warning, _savesFile.Warning }.OfType<string>());
                return avisos.Length == 0 ? null : avisos;
            }
        }
    }

    public IReadOnlyList<ClipboardCacheItem> ObterItens()
    {
        lock (_sync)
            return _itens.Select(i => i.Clonar()).ToList();
    }

    public IReadOnlyList<ClipboardSavePack> ObterSaves()
    {
        lock (_sync)
            return _saves.Select(s => s.Clonar()).ToList();
    }

    internal IReadOnlyList<(string Id, string Nome, int Quantidade)> ObterResumoDosSaves()
    {
        lock (_sync)
            return _saves.Select(save => (save.Id, save.Nome, save.Itens.Count)).ToArray();
    }

    internal IReadOnlyList<ClipboardCacheItem> ObterItensDoSave(string id)
    {
        lock (_sync)
        {
            var save = _saves.FirstOrDefault(item => item.Id == id);
            return save is null ? [] : save.Itens.Select(item => item.Clonar()).ToArray();
        }
    }

    public void IniciarMonitoramento()
    {
        if (_disposed) return;
        _capturePreference.Reload();
        if (CapturaPausada)
        {
            PararMonitoramento();
            EstadoCapturaAlterado?.Invoke();
            AvisoPersistenciaAlterado?.Invoke();
            return;
        }

        if (CapturaAtiva) return;
        try { RegistrarMonitoramento(); }
        finally { EstadoCapturaAlterado?.Invoke(); }
    }

    internal void DefinirCapturaPausada(bool pausada)
    {
        if (_disposed || (CapturaPausada == pausada && !PausaPendente))
            return;

        if (pausada)
            PararMonitoramento();

        _capturePreference.SetPaused(pausada);
        if (CapturaPausada)
            EstadoCapturaAlterado?.Invoke();
        else
            IniciarMonitoramento();

        AvisoPersistenciaAlterado?.Invoke();
    }

    private void RegistrarMonitoramento()
    {
        var parametros = new HwndSourceParameters("MaestriniDevClipboardMonitor")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };

        var source = new HwndSource(parametros);
        try
        {
            source.AddHook(WndProc);
            if (!AddClipboardFormatListener(source.Handle))
            {
                Trace.TraceWarning("Não foi possível iniciar a captura do Clipboard (Win32 {0}).",
                    Marshal.GetLastWin32Error());
                source.Dispose();
                return;
            }

            _capture = new ClipboardCaptureQueue(source.Dispatcher, LerClipboardAtual,
                (texto, origem) => AdicionarOuPromover(texto, origem));
            _hwndSource = source;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    public void PararMonitoramento()
    {
        _capture?.Dispose();
        _capture = null;

        if (_hwndSource is not null)
        {
            try
            {
                RemoveClipboardFormatListener(_hwndSource.Handle);
                _hwndSource.RemoveHook(WndProc);
            }
            finally
            {
                var source = _hwndSource;
                _hwndSource = null;
                source.Dispose();
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && !_disposed && !CapturaPausada &&
            _hwndSource?.Handle == hwnd && _capture is { } capture)
            capture.Signal(CtrlXPressionado());

        return IntPtr.Zero;
    }

    private static (string Text, string Origin)? LerClipboardAtual(bool ctrlX)
    {
        var dados = Clipboard.GetDataObject();
        if (dados is null || ObterTextoCapturavel(dados) is not { } texto)
            return null;

        return (texto, ctrlX || DadosIndicamCorte(dados) ? "Cortar" : "Copiar");
    }

    internal static string? ObterTextoCapturavel(IDataObject dados)
    {
        if (dados.GetDataPresent(FormatoColagemDoHistorico, autoConvert: false) ||
            dados.GetDataPresent(FormatoExcluirDoMonitoramento, autoConvert: false) ||
            !PermiteCapturaNoHistorico(dados) ||
            !dados.GetDataPresent(DataFormats.UnicodeText, autoConvert: false))
            return null;

        string? texto;
        if (dados is ITypedDataObject tipado)
            tipado.TryGetData(DataFormats.UnicodeText, autoConvert: true, out texto);
        else
            texto = dados.GetData(DataFormats.UnicodeText, autoConvert: true) as string;

        return string.IsNullOrWhiteSpace(texto) ? null : texto;
    }

    private static bool PermiteCapturaNoHistorico(IDataObject dados)
    {
        if (!dados.GetDataPresent(FormatoPermissaoDeHistorico, autoConvert: false))
            return true;

        MemoryStream? permissao;
        if (dados is ITypedDataObject tipado)
            tipado.TryGetData(FormatoPermissaoDeHistorico, autoConvert: false, out permissao);
        else
            permissao = dados.GetData(FormatoPermissaoDeHistorico, autoConvert: false) as MemoryStream;

        if (permissao is null || permissao.Length < sizeof(uint))
            return false;

        // O Windows usa um DWORD. O bloco nativo pode incluir bytes de alinhamento.
        Span<byte> valor = stackalloc byte[sizeof(uint)];
        var posicao = permissao.Position;
        try
        {
            permissao.Position = 0;
            permissao.ReadExactly(valor);
            return BinaryPrimitives.ReadUInt32LittleEndian(valor) == 1;
        }
        finally
        {
            permissao.Position = posicao;
        }
    }

    private static bool CtrlXPressionado()
    {
        const short keyDownMask = unchecked((short)0x8000);
        return (GetAsyncKeyState(TeclasVirtuais.TECLA_CTRL) & keyDownMask) != 0 &&
               (GetAsyncKeyState(TeclasVirtuais.TECLA_X) & keyDownMask) != 0;
    }

    private static bool DadosIndicamCorte(IDataObject dados)
    {
        try
        {
            const string formatoEfeito = "Preferred DropEffect";
            if (dados.GetDataPresent(formatoEfeito, autoConvert: false) &&
                dados.GetData(formatoEfeito, autoConvert: false) is MemoryStream ms &&
                ms.Length >= 4)
            {
                var bytes = ms.ToArray();
                var effect = BitConverter.ToInt32(bytes, 0);
                if (effect == 2) // DROPEFFECT_MOVE
                    return true;
            }
        }
        catch
        {
            // Ignora falhas de leitura auxiliar
        }

        return false;
    }

    public void AdicionarOuPromover(string texto, string origem = "Copiar", string? apelido = null)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return;

        lock (_sync)
        {
            var existente = _itens.FirstOrDefault(i => string.Equals(i.Texto, texto, StringComparison.Ordinal));
            if (existente is not null)
            {
                existente.CapturadoEm = DateTime.Now;
                existente.Origem = origem;
                if (!string.IsNullOrWhiteSpace(apelido))
                    existente.Apelido = apelido;

                if (!existente.Fixado)
                {
                    _itens.Remove(existente);
                    var posInsercao = _itens.TakeWhile(i => i.Fixado).Count();
                    _itens.Insert(posInsercao, existente);
                }
            }
            else
            {
                var novo = new ClipboardCacheItem
                {
                    Texto = texto,
                    Apelido = apelido,
                    Origem = origem,
                    Fixado = false,
                    CapturadoEm = DateTime.Now
                };

                var posInsercao = _itens.TakeWhile(i => i.Fixado).Count();
                _itens.Insert(posInsercao, novo);

                var naoFixados = _itens.Where(i => !i.Fixado).ToList();
                if (naoFixados.Count > LimiteItensNaoFixados)
                {
                    foreach (var excedente in naoFixados.Skip(LimiteItensNaoFixados))
                        _itens.Remove(excedente);
                }
            }

            ReindexarOrdemLocked();
            AgendarGravacaoCacheLocked();
        }

        CacheAlterado?.Invoke();
    }

    public void MoverParaCima(string id)
    {
        var mudou = false;
        lock (_sync)
        {
            var idx = _itens.FindIndex(i => i.Id == id);
            if (idx > 0 && _itens[idx].Fixado == _itens[idx - 1].Fixado)
            {
                (_itens[idx - 1], _itens[idx]) = (_itens[idx], _itens[idx - 1]);
                ReindexarOrdemLocked();
                AgendarGravacaoCacheLocked();
                mudou = true;
            }
        }

        if (mudou)
            CacheAlterado?.Invoke();
    }

    public void MoverParaBaixo(string id)
    {
        var mudou = false;
        lock (_sync)
        {
            var idx = _itens.FindIndex(i => i.Id == id);
            if (idx >= 0 && idx < _itens.Count - 1 && _itens[idx].Fixado == _itens[idx + 1].Fixado)
            {
                (_itens[idx + 1], _itens[idx]) = (_itens[idx], _itens[idx + 1]);
                ReindexarOrdemLocked();
                AgendarGravacaoCacheLocked();
                mudou = true;
            }
        }

        if (mudou)
            CacheAlterado?.Invoke();
    }

    public void AlternarFixado(string id)
    {
        var mudou = false;
        lock (_sync)
        {
            var item = _itens.FirstOrDefault(i => i.Id == id);
            if (item is not null)
            {
                item.Fixado = !item.Fixado;
                _itens.Remove(item);

                if (item.Fixado)
                {
                    var posFixados = _itens.TakeWhile(i => i.Fixado).Count();
                    _itens.Insert(posFixados, item);
                }
                else
                {
                    var posNaoFixados = _itens.TakeWhile(i => i.Fixado).Count();
                    _itens.Insert(posNaoFixados, item);
                }

                ReindexarOrdemLocked();
                AgendarGravacaoCacheLocked();
                mudou = true;
            }
        }

        if (mudou)
            CacheAlterado?.Invoke();
    }

    public void OrdenarPorRecentes()
    {
        lock (_sync)
        {
            var ordenados = _itens
                .OrderByDescending(i => i.Fixado)
                .ThenByDescending(i => i.CapturadoEm)
                .ToList();
            _itens.Clear();
            _itens.AddRange(ordenados);
            ReindexarOrdemLocked();
            AgendarGravacaoCacheLocked();
        }

        CacheAlterado?.Invoke();
    }

    public void OrdenarPorTextoAZ()
    {
        lock (_sync)
        {
            var ordenados = _itens
                .OrderByDescending(i => i.Fixado)
                .ThenBy(i => i.Texto, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _itens.Clear();
            _itens.AddRange(ordenados);
            ReindexarOrdemLocked();
            AgendarGravacaoCacheLocked();
        }

        CacheAlterado?.Invoke();
    }

    public void OrdenarPorOrigem()
    {
        lock (_sync)
        {
            var ordenados = _itens
                .OrderByDescending(i => i.Fixado)
                .ThenBy(i => i.Origem, StringComparer.CurrentCultureIgnoreCase)
                .ThenByDescending(i => i.CapturadoEm)
                .ToList();
            _itens.Clear();
            _itens.AddRange(ordenados);
            ReindexarOrdemLocked();
            AgendarGravacaoCacheLocked();
        }

        CacheAlterado?.Invoke();
    }

    public void RemoverItem(string id)
    {
        var mudou = false;
        lock (_sync)
        {
            if (_itens.RemoveAll(i => i.Id == id) > 0)
            {
                ReindexarOrdemLocked();
                AgendarGravacaoCacheLocked();
                mudou = true;
            }
        }

        if (mudou)
            CacheAlterado?.Invoke();
    }

    public void LimparNaoFixados()
    {
        var mudou = false;
        lock (_sync)
        {
            if (_itens.RemoveAll(i => !i.Fixado) > 0)
            {
                ReindexarOrdemLocked();
                AgendarGravacaoCacheLocked();
                mudou = true;
            }
        }

        if (mudou)
            CacheAlterado?.Invoke();
    }

    public bool CopiarParaAreaTransferencia(string id)
    {
        string? texto;
        lock (_sync)
            texto = _itens.FirstOrDefault(i => i.Id == id)?.Texto;

        if (texto is null)
            return false;

        return DefinirTextoNoClipboardSemCapturar(texto);
    }

    public bool DefinirTextoNoClipboardSemCapturar(string texto)
    {
        if (string.IsNullOrEmpty(texto))
            return false;

        try
        {
            Clipboard.SetDataObject(CriarDadosParaColagemDoHistorico(texto), copy: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static DataObject CriarDadosParaColagemDoHistorico(string texto)
    {
        var dados = new DataObject();
        dados.SetData(DataFormats.UnicodeText, texto, autoConvert: false);
        // The marker travels with the clipboard data and needs no object serialization.
        dados.SetData(FormatoColagemDoHistorico, new MemoryStream(new byte[] { 1 }, writable: false), autoConvert: false);
        return dados;
    }

    public ClipboardSavePack CriarOuAtualizarSave(
        string nome,
        string descricao,
        IEnumerable<ClipboardCacheItem> itensSelecionados,
        string? idExistente = null)
    {
        var nomeLimpo = string.IsNullOrWhiteSpace(nome)
            ? $"Save {DateTime.Now:dd/MM HH:mm}"
            : nome.Trim();

        var itensClonados = itensSelecionados
            .Select((item, idx) =>
            {
                var clone = item.Clonar();
                clone.Ordem = idx;
                return clone;
            })
            .ToList();

        ClipboardSavePack save;
        lock (_saveWrites)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var propostos = new List<ClipboardSavePack>(_saves);
            var indice = string.IsNullOrWhiteSpace(idExistente) ? -1 : propostos.FindIndex(s => s.Id == idExistente);
            var anterior = indice >= 0 ? propostos[indice] : null;
            var agora = DateTime.Now;
            save = new ClipboardSavePack
            {
                Id = anterior?.Id ?? Guid.NewGuid().ToString("N"),
                Nome = nomeLimpo,
                Descricao = descricao?.Trim() ?? string.Empty,
                CriadoEm = anterior?.CriadoEm ?? agora,
                AtualizadoEm = agora,
                Itens = itensClonados
            };

            if (indice >= 0)
                propostos[indice] = save;
            else
                propostos.Insert(0, save);

            ConfirmarSavesLocked(propostos);
        }

        SavesAlterados?.Invoke();
        return save.Clonar();
    }

    public bool CarregarSaveNoCache(string saveId, bool substituirCache)
    {
        lock (_sync)
        {
            var save = _saves.FirstOrDefault(s => s.Id == saveId);
            if (save is null)
                return false;

            if (substituirCache)
            {
                _itens.Clear();
                foreach (var item in save.Itens.OrderBy(i => i.Ordem))
                {
                    var clone = item.Clonar();
                    clone.Id = Guid.NewGuid().ToString("N");
                    _itens.Add(clone);
                }
            }
            else
            {
                foreach (var item in save.Itens.OrderByDescending(i => i.Ordem))
                {
                    _itens.RemoveAll(x => string.Equals(x.Texto, item.Texto, StringComparison.Ordinal));
                    var clone = item.Clonar();
                    clone.Id = Guid.NewGuid().ToString("N");
                    var pos = clone.Fixado ? 0 : _itens.TakeWhile(i => i.Fixado).Count();
                    _itens.Insert(pos, clone);
                }
            }

            ReindexarOrdemLocked();
            AgendarGravacaoCacheLocked();
        }

        CacheAlterado?.Invoke();
        return true;
    }

    public void RemoverSave(string saveId)
    {
        lock (_saveWrites)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var propostos = new List<ClipboardSavePack>(_saves);
            if (propostos.RemoveAll(s => s.Id == saveId) == 0)
                return;

            ConfirmarSavesLocked(propostos);
        }

        SavesAlterados?.Invoke();
    }

    public Task<bool> ExportarSaveParaArquivoAsync(
        string saveId, string caminhoArquivo, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<bool>(cancellationToken);

        ClipboardSavePack? save;
        lock (_sync)
            save = _saves.FirstOrDefault(s => s.Id == saveId)?.Clonar();

        if (save is null)
            return Task.FromResult(false);

        var destino = Path.GetFullPath(caminhoArquivo).TrimEnd(' ', '.');
        if (string.Equals(destino, _cacheFile.Path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(destino, _savesFile.Path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(destino, _capturePreference.Path, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Escolha um destino que não seja o arquivo interno do Clipboard.", nameof(caminhoArquivo));
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClipboardJsonStorage.Write(caminhoArquivo, save, cancellationToken.ThrowIfCancellationRequested);
            return true;
        }, cancellationToken);
    }

    public Task<ClipboardSavePack> ImportarSaveDeArquivoAsync(
        string caminhoArquivo, CancellationToken cancellationToken = default) =>
        Task.Run(() => ImportarSaveDeArquivo(caminhoArquivo, cancellationToken), cancellationToken);

    private ClipboardSavePack ImportarSaveDeArquivo(string caminhoArquivo, CancellationToken cancellationToken)
    {
        var importado = ClipboardJsonStorage.Read<ClipboardSavePack>(caminhoArquivo)
            ?? throw new InvalidDataException("O arquivo não contém um conjunto do Clipboard.");

        importado.Id = Guid.NewGuid().ToString("N");
        importado.Itens ??= new List<ClipboardCacheItem>();
        if (string.IsNullOrWhiteSpace(importado.Nome))
            importado.Nome = Path.GetFileNameWithoutExtension(caminhoArquivo);
        importado.Descricao ??= string.Empty;
        if (!ClipboardJsonStorage.ValidPack(importado))
            throw new InvalidDataException("O conjunto importado contém dados inválidos.");

        lock (_saveWrites)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            var propostos = new List<ClipboardSavePack>(_saves.Count + 1) { importado };
            propostos.AddRange(_saves);
            ConfirmarSavesLocked(propostos);
        }

        SavesAlterados?.Invoke();
        return importado.Clonar();
    }

    private void ReindexarOrdemLocked()
    {
        for (var i = 0; i < _itens.Count; i++)
            _itens[i].Ordem = i;
    }

    private void CarregarDoDisco()
    {
        if (_cacheFile.Load() is { } itens)
        {
            _itens.AddRange(itens.OrderByDescending(i => i.Fixado).ThenBy(i => i.Ordem));
            ReindexarOrdemLocked();
        }

        if (_savesFile.Load() is { } saves)
            _saves.AddRange(saves);
    }

    private void AgendarGravacaoCacheLocked() => _historyWriter.Schedule(_itens.Select(item => item.Clonar()).ToList());

    // _saveWrites serializes commits. Readers keep seeing the last confirmed collection during disk I/O.
    private void ConfirmarSavesLocked(List<ClipboardSavePack> propostos)
    {
        _savesFile.SaveConfirmed(propostos);
        lock (_sync)
            _saves = propostos;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _capture?.FinishPending();
        }
        finally
        {
            try { PararMonitoramento(); }
            finally
            {
                lock (_saveWrites)
                    _historyWriter.Complete();
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}

