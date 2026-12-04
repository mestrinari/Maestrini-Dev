using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class ClipboardCacheWindow : Window
{
    private readonly ClipboardCacheService _service;
    private readonly HashSet<string> _selecaoHistorico = new();
    private readonly HashSet<string> _selecaoRascunho = new();
    private List<CacheItemVm> _itensVisiveis = new();
    private ClipboardSavePack? _rascunho;
    private string _statusBase = string.Empty;
    private CancellationTokenSource? _transferencia;

    private HashSet<string> IdsSelecionados => _rascunho is null ? _selecaoHistorico : _selecaoRascunho;

    public ClipboardCacheWindow() : this(ClipboardCacheService.Instance)
    {
    }

    internal ClipboardCacheWindow(ClipboardCacheService service)
    {
        _service = service;
        InitializeComponent();
        _statusBase = StatusFooterText.Text;

        _service.IniciarMonitoramento();
        _service.CacheAlterado += OnCacheAlterado;
        _service.SavesAlterados += OnSavesAlterados;
        _service.AvisoPersistenciaAlterado += OnAvisoPersistenciaAlterado;
        _service.EstadoCapturaAlterado += AtualizarEstadoCaptura;
        Closed += OnWindowClosed;

        AtualizarListaCache();
        AtualizarListaSaves();
        AtualizarStatusPersistencia();
        AtualizarEstadoCaptura();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _transferencia?.Cancel();
        _service.CacheAlterado -= OnCacheAlterado;
        _service.SavesAlterados -= OnSavesAlterados;
        _service.AvisoPersistenciaAlterado -= OnAvisoPersistenciaAlterado;
        _service.EstadoCapturaAlterado -= AtualizarEstadoCaptura;
    }

    private void OnAvisoPersistenciaAlterado() => Dispatcher.BeginInvoke(AtualizarStatusPersistencia);

    private void OnCacheAlterado()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_rascunho is null)
                AtualizarListaCache();
            AtualizarStatusPersistencia();
        });
    }

    private void OnSavesAlterados()
    {
        Dispatcher.BeginInvoke(() =>
        {
            AtualizarListaSaves();
            AtualizarStatusPersistencia();
        });
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void Fechar_Click(object sender, RoutedEventArgs e) => Close();

    private void AlternarCaptura_Click(object sender, RoutedEventArgs e)
    {
        if (_service.PausaPendente)
            _service.DefinirCapturaPausada(true);
        else if (_service.CapturaAtiva || _service.CapturaPausada)
            _service.DefinirCapturaPausada(!_service.CapturaPausada);
        else
            _service.IniciarMonitoramento();
    }

    private void AtualizarEstadoCaptura()
    {
        if (_service.CapturaPausada)
        {
            EstadoCapturaText.Text = "Captura pausada";
            AlternarCapturaButton.Content = _service.PausaPendente ? "Salvar pausa novamente" : "Retomar captura";
            AlternarCapturaButton.ToolTip = null;
        }
        else if (_service.CapturaAtiva)
        {
            EstadoCapturaText.Text = "Captura automática ativa";
            AlternarCapturaButton.Content = "Pausar captura";
            AlternarCapturaButton.ToolTip = "A pausa permanece após reiniciar o Panda.";
        }
        else
        {
            EstadoCapturaText.Text = "Captura automática indisponível";
            AlternarCapturaButton.Content = "Tentar novamente";
            AlternarCapturaButton.ToolTip = null;
        }
    }

    private void AtualizarListaCache()
    {
        var todos = ObterItensDoPainel();
        var filtro = FiltroTextBox.Text?.Trim() ?? string.Empty;

        var filtrados = string.IsNullOrEmpty(filtro)
            ? todos
            : todos.Where(i =>
                i.Texto.Contains(filtro, StringComparison.CurrentCultureIgnoreCase) ||
                i.Origem.Contains(filtro, StringComparison.CurrentCultureIgnoreCase)).ToList();

        // Remove da seleção IDs que não existem mais
        var idsValidos = new HashSet<string>(todos.Select(t => t.Id));
        IdsSelecionados.RemoveWhere(id => !idsValidos.Contains(id));

        _itensVisiveis = filtrados.Select((item, index) => new CacheItemVm(item, index + 1, IdsSelecionados.Contains(item.Id))).ToList();
        CacheItemsControl.ItemsSource = _itensVisiveis;

        var titulo = _rascunho is null ? "Cache Atual" : "Rascunho do save";
        ContadorCacheText.Text = $"{titulo} ({todos.Count} {(todos.Count == 1 ? "item" : "itens")})";
        CacheVazioText.Text = _rascunho is null ? "Nenhum item no cache." : "Nenhum item no rascunho.";
        CacheVazioText.Visibility = _itensVisiveis.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AtualizarResumoSelecao();
    }

    private IReadOnlyList<ClipboardCacheItem> ObterItensDoPainel() =>
        _rascunho is { } rascunho ? rascunho.Itens : _service.ObterItens();

    private void AtualizarListaSaves()
    {
        var saves = _service.ObterSaves();
        var vms = saves.Select(s => new SavePackVm(s)).ToList();
        SavesItemsControl.ItemsSource = vms;
        ContadorSavesText.Text = $"Saves Montados ({saves.Count})";
        SavesVazioText.Visibility = saves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AtualizarResumoSelecao()
    {
        var qtd = IdsSelecionados.Count;
        if (qtd > 0)
        {
            SelecionadosInfoText.Text = $"{qtd} {(qtd == 1 ? "item marcado" : "itens marcados")} para o save";
            SalvarPacoteButton.Content = _rascunho is null
                ? $"💾 Salvar Pacote ({qtd} selecionados)"
                : $"💾 Atualizar Save ({qtd} selecionados)";
        }
        else
        {
            SelecionadosInfoText.Text = _rascunho is null ? "Nenhum marcado · salva o cache inteiro" : "Nenhum marcado · salva o rascunho inteiro";
            SalvarPacoteButton.Content = _rascunho is null
                ? "💾 Salvar Pacote (Cache Atual)"
                : "💾 Atualizar Save";
        }
    }

    private void FiltroTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        AtualizarListaCache();
    }

    private void AdicionarManual_Click(object sender, RoutedEventArgs e)
    {
        var texto = NovoItemTextBox.Text;
        if (string.IsNullOrWhiteSpace(texto))
            return;

        if (!EditarRascunho(itens =>
        {
            var item = itens.FirstOrDefault(i => i.Texto == texto) ?? new ClipboardCacheItem { Texto = texto };
            item.Origem = "Manual";
            item.CapturadoEm = DateTime.Now;
            if (!item.Fixado)
            {
                itens.Remove(item);
                itens.Insert(itens.TakeWhile(i => i.Fixado).Count(), item);
            }
        }))
        {
            _service.AdicionarOuPromover(texto, "Manual");
        }
        NovoItemTextBox.Clear();
        DefinirStatus(_rascunho is null ? "Item adicionado ao cache." : "Item adicionado ao rascunho.");
    }

    private void OrdenarRecentes_Click(object sender, RoutedEventArgs e)
    {
        if (OrdenarRascunho(itens => itens.ThenByDescending(i => i.CapturadoEm)))
            return;
        _service.OrdenarPorRecentes();
        DefinirStatus("Cache ordenado por mais recentes (fixados mantidos no topo).");
    }

    private void OrdenarAZ_Click(object sender, RoutedEventArgs e)
    {
        if (OrdenarRascunho(itens => itens.ThenBy(i => i.Texto, StringComparer.CurrentCultureIgnoreCase)))
            return;
        _service.OrdenarPorTextoAZ();
        DefinirStatus("Cache ordenado de A–Z (fixados mantidos no topo).");
    }

    private void OrdenarOrigem_Click(object sender, RoutedEventArgs e)
    {
        if (OrdenarRascunho(itens => itens.ThenBy(i => i.Origem, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(i => i.CapturadoEm)))
            return;
        _service.OrdenarPorOrigem();
        DefinirStatus("Cache agrupado por origem (Copiar / Cortar / Manual).");
    }

    private void LimparCache_Click(object sender, RoutedEventArgs e)
    {
        if (EditarRascunho(itens => itens.RemoveAll(i => !i.Fixado)))
            return;
        _service.LimparNaoFixados();
        DefinirStatus("Itens não fixados removidos do cache.");
    }

    private void SelecaoItem_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: CacheItemVm vm } || !_itensVisiveis.Contains(vm))
            return;

        if (vm.Selecionado)
            IdsSelecionados.Add(vm.Id);
        else
            IdsSelecionados.Remove(vm.Id);

        AtualizarResumoSelecao();
    }

    private void MarcarTodos_Click(object sender, RoutedEventArgs e)
    {
        foreach (var vm in _itensVisiveis)
            IdsSelecionados.Add(vm.Id);

        AtualizarListaCache();
    }

    private void DesmarcarTodos_Click(object sender, RoutedEventArgs e)
    {
        IdsSelecionados.Clear();
        AtualizarListaCache();
    }

    private void CriarBotaoCacheItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        BotaoColarCacheWindow.CriarEmTela(vm.TextoCompleto, vm.Modelo.Apelido);
        DefinirStatus($"Botão flutuante criado em tela para: {vm.Preview}");
    }

    private void CriarBotoesSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavePackVm vm })
            return;

        var limite = Math.Min(vm.Modelo.Itens.Count, 12);
        for (var i = 0; i < limite; i++)
        {
            var item = vm.Modelo.Itens[i];
            BotaoColarCacheWindow.CriarEmTela(item.Texto, item.Apelido);
        }

        DefinirStatus($"{limite} {(limite == 1 ? "botão criado" : "botões criados")} em tela do save '{vm.Nome}'.");
    }

    private void CopiarItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        var copiado = _rascunho is null
            ? _service.CopiarParaAreaTransferencia(vm.Id)
            : _service.DefinirTextoNoClipboardSemCapturar(vm.TextoCompleto);
        if (copiado)
            DefinirStatus($"Copiado para área de transferência: {vm.Preview}");
    }

    private void FixarItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        if (!EditarRascunho(itens =>
        {
            var item = itens.FirstOrDefault(i => i.Id == vm.Id);
            if (item is null)
                return;

            item.Fixado = !item.Fixado;
            itens.Remove(item);
            itens.Insert(itens.TakeWhile(i => i.Fixado).Count(), item);
        }))
        {
            _service.AlternarFixado(vm.Id);
        }
    }

    private void MoverCima_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        if (!MoverNoRascunho(vm.Id, -1))
            _service.MoverParaCima(vm.Id);
    }

    private void MoverBaixo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        if (!MoverNoRascunho(vm.Id, 1))
            _service.MoverParaBaixo(vm.Id);
    }

    private void RemoverItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CacheItemVm vm })
            return;

        IdsSelecionados.Remove(vm.Id);
        if (!EditarRascunho(itens => itens.RemoveAll(i => i.Id == vm.Id)))
            _service.RemoverItem(vm.Id);
    }

    private bool EditarRascunho(Action<List<ClipboardCacheItem>> editar)
    {
        if (_rascunho is null)
            return false;

        editar(_rascunho.Itens);
        AtualizarListaCache();
        return true;
    }

    private bool MoverNoRascunho(string id, int deslocamento) => EditarRascunho(itens =>
    {
        var origem = itens.FindIndex(i => i.Id == id);
        var destino = origem + deslocamento;
        if (origem >= 0 && destino >= 0 && destino < itens.Count && itens[origem].Fixado == itens[destino].Fixado)
            (itens[origem], itens[destino]) = (itens[destino], itens[origem]);
    });

    private bool OrdenarRascunho(Func<IOrderedEnumerable<ClipboardCacheItem>, IOrderedEnumerable<ClipboardCacheItem>> ordenar) =>
        EditarRascunho(itens =>
        {
            var ordenados = ordenar(itens.OrderByDescending(i => i.Fixado)).ToList();
            itens.Clear();
            itens.AddRange(ordenados);
        });

    private void SalvarPacote_Click(object sender, RoutedEventArgs e)
    {
        var todos = ObterItensDoPainel();
        var selecionados = IdsSelecionados.Count > 0
            ? todos.Where(i => IdsSelecionados.Contains(i.Id)).ToList()
            : todos;

        if (selecionados.Count == 0)
        {
            DefinirStatus("Adicione pelo menos um item para salvar o conjunto.");
            return;
        }

        ClipboardSavePack salvo;
        try
        {
            salvo = _service.CriarOuAtualizarSave(
                NomeSaveTextBox.Text,
                DescricaoSaveTextBox.Text,
                selecionados,
                _rascunho?.Id);
        }
        catch (IOException error)
        {
            DefinirStatus($"Erro ao salvar o conjunto: {error.Message}");
            return;
        }

        DefinirStatus(_rascunho is null
            ? $"Save '{salvo.Nome}' criado com {salvo.Itens.Count} itens."
            : $"Save '{salvo.Nome}' atualizado com {salvo.Itens.Count} itens.");

        ResetarMontador();
    }

    private void CarregarSaveSubstituir_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavePackVm vm })
            return;

        if (_service.CarregarSaveNoCache(vm.Id, substituirCache: true))
            DefinirStatus($"Save '{vm.Nome}' carregado (cache substituído).");
    }

    private void CarregarSaveMesclar_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavePackVm vm })
            return;

        if (_service.CarregarSaveNoCache(vm.Id, substituirCache: false))
            DefinirStatus($"Itens de '{vm.Nome}' mesclados no topo do cache.");
    }

    private void EditarSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavePackVm vm })
            return;

        IniciarEdicaoSave(vm.Modelo);
    }

    internal void IniciarEdicaoSave(ClipboardSavePack save)
    {
        _rascunho = save.Clonar();
        _rascunho.Itens = _rascunho.Itens.OrderBy(i => i.Ordem).ToList();
        foreach (var item in _rascunho.Itens)
            item.Id = Guid.NewGuid().ToString("N");

        _selecaoRascunho.Clear();
        NomeSaveTextBox.Text = save.Nome;
        DescricaoSaveTextBox.Text = save.Descricao;
        TituloMontadorText.Text = $"EDITANDO SAVE: {save.Nome.ToUpperInvariant()}";
        CancelarEdicaoSaveBtn.Visibility = Visibility.Visible;

        AtualizarListaCache();
        DefinirStatus("Edite o rascunho à esquerda e clique em Atualizar Save.");
    }

    private void CancelarEdicaoSave_Click(object sender, RoutedEventArgs e)
    {
        ResetarMontador();
        DefinirStatus("Edição cancelada.");
    }

    private void ResetarMontador()
    {
        IdsSelecionados.Clear();
        _rascunho = null;
        NomeSaveTextBox.Clear();
        DescricaoSaveTextBox.Clear();
        TituloMontadorText.Text = "MONTAR NOVO SAVE";
        CancelarEdicaoSaveBtn.Visibility = Visibility.Collapsed;
        AtualizarListaCache();
    }

    private async void ExportarSave_Click(object sender, RoutedEventArgs e)
    {
        if (_transferencia is not null || sender is not Button { Tag: SavePackVm vm })
            return;

        var dialog = new SaveFileDialog
        {
            Title = "Exportar Save de Clipboard",
            Filter = "Arquivo JSON (*.json)|*.json",
            FileName = $"{SanitizarNomeArquivo(vm.Nome)}.json"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        await ExecutarTransferenciaAsync("exportar", "Exportando save…", async token =>
        {
            var exportado = await _service.ExportarSaveParaArquivoAsync(vm.Id, dialog.FileName, token);
            return exportado
                ? $"Save '{vm.Nome}' exportado para {dialog.FileName}"
                : "O save selecionado não está mais disponível.";
        });
    }

    private async void ImportarSave_Click(object sender, RoutedEventArgs e)
    {
        if (_transferencia is not null)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Importar Save de Clipboard",
            Filter = "Arquivo JSON (*.json)|*.json"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        await ExecutarTransferenciaAsync("importar", "Importando save…", async token =>
        {
            var importado = await _service.ImportarSaveDeArquivoAsync(dialog.FileName, token);
            return $"Save '{importado.Nome}' importado com {importado.Itens.Count} itens.";
        });
    }

    private async Task ExecutarTransferenciaAsync(
        string acao, string progresso, Func<CancellationToken, Task<string>> executar)
    {
        using var transferencia = new CancellationTokenSource();
        _transferencia = transferencia;
        ImportarSaveButton.IsEnabled = SalvarPacoteButton.IsEnabled = SavesItemsControl.IsEnabled = false;
        DefinirStatus(progresso);

        try
        {
            var mensagem = await executar(transferencia.Token);
            if (!transferencia.IsCancellationRequested)
                DefinirStatus(mensagem);
        }
        catch (OperationCanceledException) when (transferencia.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or IOException or
                                     UnauthorizedAccessException or ArgumentException or ObjectDisposedException)
        {
            if (!transferencia.IsCancellationRequested)
            {
                var detalhe = error is JsonException ? "JSON inválido para um conjunto do Clipboard." : error.Message;
                DefinirStatus($"Erro ao {acao} save: {detalhe}");
            }
        }
        finally
        {
            _transferencia = null;
            if (!transferencia.IsCancellationRequested)
                ImportarSaveButton.IsEnabled = SalvarPacoteButton.IsEnabled = SavesItemsControl.IsEnabled = true;
        }
    }

    private void ExcluirSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavePackVm vm })
            return;

        try
        {
            _service.RemoverSave(vm.Id);
        }
        catch (IOException error)
        {
            DefinirStatus($"Erro ao excluir o conjunto: {error.Message}");
            return;
        }

        if (_rascunho?.Id == vm.Id)
            ResetarMontador();
        DefinirStatus($"Save '{vm.Nome}' removido.");
    }

    private void DefinirStatus(string mensagem)
    {
        _statusBase = $"{DateTime.Now:HH:mm:ss} · {mensagem}";
        AtualizarStatusPersistencia();
    }

    private void AtualizarStatusPersistencia()
    {
        var warning = _service.AvisoPersistencia;
        StatusFooterText.Text = warning == null ? _statusBase : $"{warning} · {_statusBase}";
        StatusFooterText.ToolTip = warning;
    }

    private static string SanitizarNomeArquivo(string nome)
    {
        var invalidos = System.IO.Path.GetInvalidFileNameChars();
        var limpo = new string(nome.Select(c => invalidos.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(limpo) ? "clipboard-save" : limpo;
    }

    private sealed class CacheItemVm
    {
        public ClipboardCacheItem Modelo { get; }
        public string Id => Modelo.Id;
        public bool Selecionado { get; set; }
        public string IndiceTexto { get; }
        public string Preview => Modelo.PreviewTexto;
        public string TextoCompleto => Modelo.Texto;
        public string Origem => Modelo.Origem;
        public string HorarioTexto => Modelo.CapturadoEm.ToString("dd/MM HH:mm:ss");

        public Brush CorBorda => Modelo.Fixado
            ? new SolidColorBrush(Color.FromRgb(217, 119, 6))
            : new SolidColorBrush(Color.FromRgb(36, 59, 85));

        public Brush CorBotaoFixar => Modelo.Fixado
            ? new SolidColorBrush(Color.FromRgb(180, 83, 9))
            : new SolidColorBrush(Color.FromRgb(19, 38, 61));

        public Brush CorOrigem => Modelo.Origem switch
        {
            "Cortar" => new SolidColorBrush(Color.FromRgb(153, 27, 27)),
            "Manual" => new SolidColorBrush(Color.FromRgb(109, 40, 217)),
            _ => new SolidColorBrush(Color.FromRgb(15, 76, 129))
        };

        public CacheItemVm(ClipboardCacheItem modelo, int indice, bool selecionado)
        {
            Modelo = modelo;
            IndiceTexto = $"#{indice}";
            Selecionado = selecionado;
        }
    }

    private sealed class SavePackVm
    {
        public ClipboardSavePack Modelo { get; }
        public string Id => Modelo.Id;
        public string Nome => Modelo.Nome;
        public string QuantidadeTexto => $"{Modelo.Itens.Count} {(Modelo.Itens.Count == 1 ? "item" : "itens")}";
        public string DescricaoOuResumo => string.IsNullOrWhiteSpace(Modelo.Descricao)
            ? Modelo.ResumoItens
            : $"{Modelo.Descricao} · {Modelo.ResumoItens}";
        public string ResumoCompleto => string.Join("\n", Modelo.Itens.Select((i, idx) => $"{idx + 1}. {i.PreviewTexto}"));

        public SavePackVm(ClipboardSavePack modelo)
        {
            Modelo = modelo;
        }
    }
}

