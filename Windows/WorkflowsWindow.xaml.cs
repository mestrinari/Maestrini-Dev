using System.Text.Json;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services;
namespace MaestriniDev.Windows;
public partial class WorkflowsWindow : Window
{
 private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
 private ApiTrafficEntry[] _snapshot = [];
 private long _revision = -1;
 private bool _paused => _connectionView.Paused;
 private readonly SystemNetworkMonitor _network;
 private readonly HttpCaptureService _capture = new();
 private readonly PacketCaptureService _packets = new();
 private readonly DispatcherTimer _networkTimer = new() { Interval = TimeSpan.FromSeconds(1) };
 private readonly ConnectionViewState _connectionView = new();
 private bool _sampling, _closing, _canClose, _busy, _isClosed;
 private bool _applicationExit;
 private TaskCompletionSource<bool>? _closeCompletion;
 private Task? _httpShutdown;
 private CancellationTokenSource? _packetConversion;
 public WorkflowsWindow() : this(new SystemNetworkMonitor()) { }
 internal WorkflowsWindow(SystemNetworkMonitor network)
 {
  _network = network;
  InitializeComponent();
  _timer.Tick += (_, _) => Refresh();
  _networkTimer.Tick += async (_, _) => await SampleConnections();
  Loaded += async (_, _) =>
  {
   Refresh(); _timer.Start(); _networkTimer.Start();
   await RecoverPacketsAsync();
   await SampleConnections();
  };
  Closed += (_, _) => { _isClosed = true; _timer.Stop(); _networkTimer.Stop(); _closeCompletion?.TrySetResult(true); };
 }

 internal Task<bool> RequestCloseAsync(bool applicationExit = false)
 {
  if (_isClosed) return Task.FromResult(true);
  if (_closeCompletion is not null) return _closeCompletion.Task;
  if (_busy)
  {
   if (applicationExit) _packetConversion?.Cancel();
   return Task.FromResult(false);
  }
  _applicationExit = applicationExit;
  var completion = _closeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
  Close();
  if (!_closing && !_isClosed) CancelClose();
  return completion.Task;
 }

 private async Task RecoverPacketsAsync()
 {
  _busy = true;
  RefreshPacketControls();
  try
  {
   if (Application.Current is Maestrini_Dev.App app) await app.PacketRecovery;
   await _packets.RecoverPendingAsync();
   if (_packets.ConversionPending) PacketStatus.Text = $"Conversão pendente. ETL preservado em {_packets.FilePath}.";
  }
  catch (Exception error) { ShowPacketError(error); }
  finally { _busy = false; RefreshPacketControls(); }
 }
 private void Refresh()
 {
  if (_paused) return;
  if (ApiTrafficMonitor.SnapshotSince(_revision) is not { } snapshot) return;
  _revision = snapshot.Revision; _snapshot = snapshot.Entries; ApplyHttpFilter();
 }
 private void ApplyHttpFilter()
 {
  if (RequestsGrid == null || SearchBox == null || StateFilter == null) return;
  var selected = (RequestsGrid.SelectedItem as ApiTrafficEntry)?.Id;
  var rows = FlowHistoryFilter.Http(_snapshot, SearchBox.Text, (FlowHttpFilter)StateFilter.SelectedIndex);
  RequestsGrid.ItemsSource = rows;
  RequestsGrid.SelectedItem = rows.FirstOrDefault(item => item.Id == selected);
  CountText.Text = $"{rows.Length} visíveis / {_snapshot.Length} registradas · {_snapshot.Count(FlowHistoryFilter.IsInProgress)} em andamento" + (_paused ? " · Visualização pausada (captura continua)" : " · Ao vivo");
 }
 private void Search_Changed(object sender, TextChangedEventArgs e)
 {
  ApplyHttpFilter();
  ApplyConnectionFilter();
 }
 private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyHttpFilter();
 private void Request_Selected(object sender, SelectionChangedEventArgs e)
 {
  if (SummaryBox == null) return;
  var item = RequestsGrid.SelectedItem as ApiTrafficEntry;
  SummaryBox.Text = item == null ? "Selecione uma chamada para inspecionar." : $"{item.Method} {item.Url}\nEstado: {item.State}\nHTTP: {item.StatusLabel}\nInício: {item.Started.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}\nDuração total: {item.DurationMs} ms (inclui preparação e latência)\nResposta: {item.Bytes} bytes\nOrigem: {item.Source}\nID: {item.Id}\n{item.Error}";
  RequestHeadersBox.Text = item?.RequestHeaders ?? "";
  RequestBodyBox.Text = Pretty(item?.RequestBody ?? "");
  ResponseHeadersBox.Text = item?.ResponseHeaders ?? "";
  ResponseBodyBox.Text = Pretty(item?.ResponseBody ?? "");
 }
 private static string Pretty(string text) { try { using var doc = JsonDocument.Parse(text); return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }); } catch (JsonException) { return text; } }
 private void Clear_Click(object sender, RoutedEventArgs e) { ApiTrafficMonitor.Clear(); _network.Clear(); _connectionView.Clear(); _snapshot = []; _revision = -1; ApplyHttpFilter(); ApplyConnectionFilter(); if (!_paused) Refresh(); }
 private void Pause_Click(object sender, RoutedEventArgs e) { _connectionView.SetPaused(!_paused); PauseButton.Content = _paused ? "Retomar visualização" : "Pausar visualização"; if (!_paused) Refresh(); ApplyHttpFilter(); ApplyConnectionFilter(); }

 private async Task SampleConnections()
 {
  if (_sampling || _closing) return;
  _sampling = true;
  var generation = _connectionView.Generation;
  try
  {
   var rows = await Task.Run(_network.Refresh);
   if (!_closing && _connectionView.Publish(generation, rows)) ApplyConnectionFilter();
  }
  catch (Exception ex) { if (!_closing && !_paused && generation == _connectionView.Generation) ConnectionsStatus.Text = "Falha na amostragem: " + ex.Message; }
  finally { _sampling = false; }
 }
 private void ApplyConnectionFilter()
 {
  if (ConnectionsGrid == null || ConnectionsStatus == null || SearchBox == null) return;
  var selected = (ConnectionsGrid.SelectedItem as NetworkConnection)?.Key;
  var rows = FlowHistoryFilter.Connections(_connectionView.Visible, SearchBox.Text);
  ConnectionsGrid.ItemsSource = rows;
  ConnectionsGrid.SelectedItem = rows.FirstOrDefault(x => x.Key == selected);
  ConnectionsStatus.Text = $"{rows.Length} visíveis / {_connectionView.Visible.Length} registros · {_connectionView.Visible.Count(x => x.Active)} observados · amostra de 1 s · UDP: somente endpoint local";
 }
 private async void Capture_Click(object sender, RoutedEventArgs e)
 {
  if (_busy) return;
  var stopping = _capture.State is HttpCaptureState.Running or HttpCaptureState.CleanupPending;
  if (!stopping && (!int.TryParse(ProxyPort.Text, out var candidate) || candidate is < 1024 or > 65535))
  { CaptureStatus.Text = "Escolha uma porta entre 1024 e 65535."; return; }
  _busy = true; RefreshCaptureControls();
  CaptureStatus.Text = stopping ? "Encerrando captura HTTP…" : "Iniciando captura HTTP…";
  try
  {
   if (stopping)
   {
    await Task.Run(_capture.Dispose);
    CaptureStatus.Text = "Captura HTTP encerrada.";
   }
   else
   {
    var port = int.Parse(ProxyPort.Text);
    var decrypt = DecryptHttps.IsChecked == true;
    var system = UseSystemProxy.IsChecked == true;
    await Task.Run(() => _capture.Start(port, decrypt, system));
    CaptureStatus.Text = $"Proxy ativo em 127.0.0.1:{port} · {(system ? "proxy do Windows habilitado" : "configure o proxy nos aplicativos")} · {(decrypt ? "inspeção HTTPS habilitada" : "HTTPS em túnel criptografado")}";
   }
  }
  catch (Exception ex) { ShowCaptureError(ex); }
  finally
  {
   _busy = false;
   RefreshCaptureControls();
  }
 }
 private void ShowCaptureError(Exception error)
 {
  var details = error is AggregateException aggregate
      ? string.Join(" ", aggregate.Flatten().InnerExceptions.Select(cause => cause.Message))
      : error.Message;
  CaptureStatus.Text = _capture.CleanupPending
      ? "Encerramento do proxy pendente. Clique em Tentar encerrar novamente. " + details
      : "Não foi possível alterar a captura: " + details;
 }
 private void RefreshCaptureControls()
 {
  var state = _capture.State;
  CaptureButton.Content = state switch
  {
   HttpCaptureState.CleanupPending => "Tentar encerrar novamente",
   HttpCaptureState.Running => "Parar proxy",
   _ => "Iniciar proxy"
  };
  CaptureButton.IsEnabled = !_busy && state is not (HttpCaptureState.Starting or HttpCaptureState.Stopping);
  ProxyPort.IsEnabled = UseSystemProxy.IsEnabled = DecryptHttps.IsEnabled = !_busy && state == HttpCaptureState.Stopped;
 }
 private async void Packets_Click(object sender, RoutedEventArgs e)
 {
  if (_busy) return;
  if (_packets.Running || _packets.ConversionPending)
  {
   await RunPacketOperationAsync(cancellation => _packets.StopAsync(cancellation), conversion: true);
   return;
  }

  var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Captura Pktmon (*.etl)|*.etl", FileName = $"maestrini-network-{DateTime.Now:yyyyMMdd-HHmmss}.etl", OverwritePrompt = false };
  if (dialog.ShowDialog(this) != true) return;
  await RunPacketOperationAsync(async _ =>
  {
   await _packets.StartAsync(dialog.FileName);
   return dialog.FileName;
  }, conversion: false);
 }
 private async void ConvertEtl_Click(object sender, RoutedEventArgs e)
 {
  if (_busy || _packets.Running || _packets.ConversionPending) return;
  var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Captura Pktmon (*.etl)|*.etl", CheckFileExists = true };
  if (dialog.ShowDialog(this) != true) return;
  await RunPacketOperationAsync(cancellation => _packets.ConvertExistingAsync(dialog.FileName, cancellation), conversion: true);
 }
 private async Task RunPacketOperationAsync(Func<CancellationToken, Task<string>> operation, bool conversion)
 {
  _busy = true;
  PacketsButton.IsEnabled = ConvertEtlButton.IsEnabled = DeferPacketConversionButton.IsEnabled = false;
  using var cancellation = new CancellationTokenSource();
  if (conversion)
  {
   _packetConversion = cancellation;
   CancelPacketConversionButton.IsEnabled = true;
   PacketStatus.Text = "Preparando PCAPNG…";
  }
  try
  {
   var path = await operation(cancellation.Token);
   PacketStatus.Text = conversion ? "Captura salva: " + path : "Capturando pacotes (128 MB circular): " + path;
  }
  catch (OperationCanceledException) { PacketStatus.Text = $"Conversão cancelada. ETL preservado em {_packets.FilePath}."; }
  catch (Exception ex) { ShowPacketError(ex); }
  finally
  {
   _packetConversion = null;
   CancelPacketConversionButton.IsEnabled = false;
   _busy = false;
   RefreshPacketControls();
  }
 }
 private void DeferPacketConversion_Click(object sender, RoutedEventArgs e)
 {
  if (_busy || !_packets.ConversionPending) return;
  try { PacketStatus.Text = $"ETL preservado em {_packets.DeferConversion()}."; }
  catch (Exception ex) { ShowPacketError(ex); }
  RefreshPacketControls();
 }
 private void CancelPacketConversion_Click(object sender, RoutedEventArgs e)
 {
  _packetConversion?.Cancel();
  CancelPacketConversionButton.IsEnabled = false;
 }
 private void ShowPacketError(Exception error)
 {
  PacketStatus.Text = _packets.ConversionPending
      ? $"{error.Message} ETL preservado em {_packets.FilePath}."
      : error.Message;
 }
 private void RefreshPacketControls()
 {
  PacketsButton.IsEnabled = !_busy;
  ConvertEtlButton.IsEnabled = !_busy && !_packets.Running && !_packets.ConversionPending;
  DeferPacketConversionButton.IsEnabled = !_busy && _packets.ConversionPending;
  PacketsButton.Content = _packets.Running ? "Parar e salvar PCAPNG"
      : _packets.ConversionPending ? "Tentar salvar PCAPNG" : "Capturar pacotes…";
 }
 private async void Export_Click(object sender, RoutedEventArgs e)
 {
  if (_busy || _closing) return;
  var includeDetails = IncludeExportDetails.IsChecked == true;
  var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Histórico JSON (*.json)|*.json",
      FileName = $"maestrini-network-{DateTime.Now:yyyyMMdd-HHmmss}.json", OverwritePrompt = true };
  if (dialog.ShowDialog(this) != true) return;
  _busy = true; ExportButton.IsEnabled = false;
  try
  {
   await FlowHistoryExport.WriteAsync(dialog.FileName, _snapshot, _connectionView.Visible, includeDetails);
  }
  catch (Exception ex) { MessageBox.Show(this, ex.Message, "Falha ao exportar"); }
  finally { _busy = false; ExportButton.IsEnabled = true; }
 }
 protected override async void OnClosing(CancelEventArgs e)
 {
  base.OnClosing(e);
  if (e.Cancel || _canClose) return;
  e.Cancel = true;
  if (_closing) return;
  if (_busy)
  {
   CancelClose();
   return;
  }
  _closing = true; IsEnabled = false;
  // Leave the current WPF Closing event before issuing the final Close.
  await Task.Yield();
  var failures = new List<string>();
  var httpShutdown = _httpShutdown is { IsCompleted: false } pending ? pending : _httpShutdown = Task.Run(_capture.Dispose);
  try { await httpShutdown.WaitAsync(TimeSpan.FromSeconds(5)); }
  catch (Exception error)
  {
   failures.Add("Proxy ou certificado: " + error.Message);
   ShowCaptureError(error);
   if (!httpShutdown.IsCompleted) _ = ObserveHttpShutdownAsync(httpShutdown);
  }
  try { await _packets.StopForExitAsync(); }
  catch (Exception error)
  {
   failures.Add("Pktmon: " + error.Message);
   ShowPacketError(error);
  }

  if (failures.Count > 0)
  {
   var detail = string.Join("\n", failures);
   var proxyWarning = _capture.Running
       ? " Se o Windows ainda estiver usando o proxy da captura, a navegação pode ficar indisponível até a restauração."
       : string.Empty;
   if (!_applicationExit || MessageBox.Show(this,
        "A recuperação de rede ficou pendente e será tentada na próxima abertura." + proxyWarning + "\n\nSair agora?\n\n" + detail,
        "Flow · Network", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
   {
    if (!_applicationExit)
     MessageBox.Show(this, "Não foi possível encerrar a captura. Tente novamente antes de fechar.\n" + detail, "Flow · Network");
    CancelClose();
    return;
   }
  }

  _packets.LeavePendingForExit();
  _canClose = true;
  Close();
  if (!_isClosed) CancelClose();
 }

 private async Task ObserveHttpShutdownAsync(Task shutdown)
 {
  try
  {
   await shutdown;
   if (!_isClosed) CaptureStatus.Text = "Captura HTTP encerrada.";
  }
  catch (Exception error)
  {
   if (!_isClosed) ShowCaptureError(error);
  }
  finally
  {
   if (!_isClosed) RefreshCaptureControls();
  }
 }

 private void CancelClose()
 {
  _canClose = _closing = _applicationExit = false;
  IsEnabled = true;
  RefreshCaptureControls();
  RefreshPacketControls();
  _closeCompletion?.TrySetResult(false);
  _closeCompletion = null;
 }
}
