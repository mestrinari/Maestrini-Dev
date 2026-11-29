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
 private readonly SystemNetworkMonitor _network = new();
 private readonly HttpCaptureService _capture = new();
 private readonly PacketCaptureService _packets = new();
 private readonly DispatcherTimer _networkTimer = new() { Interval = TimeSpan.FromSeconds(1) };
 private readonly ConnectionViewState _connectionView = new();
 private bool _sampling, _closing, _canClose, _busy;
 public WorkflowsWindow()
 {
  InitializeComponent();
  _timer.Tick += (_, _) => Refresh();
  _networkTimer.Tick += async (_, _) => await SampleConnections();
  Loaded += async (_, _) => { Refresh(); _timer.Start(); _networkTimer.Start(); await SampleConnections(); };
  Closing += Window_Closing;
  Closed += (_, _) => { _timer.Stop(); _networkTimer.Stop(); };
 }
 private void Refresh()
 {
  if (_paused) return;
  var snapshot = ApiTrafficMonitor.Snapshot();
  if (_revision == snapshot.Revision) return;
  _revision = snapshot.Revision; _snapshot = snapshot.Entries; ApplyFilter();
 }
 private void ApplyFilter()
 {
  if (RequestsGrid == null || SearchBox == null || StateFilter == null) return;
  var selected = (RequestsGrid.SelectedItem as ApiTrafficEntry)?.Id;
  var query = SearchBox.Text.Trim();
  var rows = _snapshot.Where(item => $"{item.Method} {item.Url} {item.StatusLabel} {item.Source} {item.State}".Contains(query, StringComparison.OrdinalIgnoreCase))
   .Where(item => StateFilter.SelectedIndex switch {
    1 => item.State == "Pendente", 2 => item.Status is >= 200 and < 400,
    3 => item.Status >= 400 || item.State is "Falha" or "Timeout", 4 => item.State == "Cancelada", _ => true
   }).ToArray();
  RequestsGrid.ItemsSource = rows;
  RequestsGrid.SelectedItem = rows.FirstOrDefault(item => item.Id == selected);
  CountText.Text = $"{rows.Length} visíveis / {_snapshot.Length} registradas · {_snapshot.Count(item => item.State == "Pendente")} pendentes" + (_paused ? " · Visualização pausada (captura continua)" : " · Ao vivo");
  ApplyConnectionFilter();
 }
 private void Search_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();
 private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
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
 private void Clear_Click(object sender, RoutedEventArgs e) { ApiTrafficMonitor.Clear(); _network.Clear(); _connectionView.Clear(); _snapshot = []; _revision = -1; ApplyFilter(); if (!_paused) Refresh(); }
 private void Pause_Click(object sender, RoutedEventArgs e) { _connectionView.SetPaused(!_paused); PauseButton.Content = _paused ? "Retomar visualização" : "Pausar visualização"; if (!_paused) Refresh(); ApplyFilter(); }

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
  if (ConnectionsGrid == null || ConnectionsStatus == null) return;
  var query = SearchBox.Text.Trim();
  var selected = (ConnectionsGrid.SelectedItem as NetworkConnection)?.Key;
  var rows = _connectionView.Visible.Where(x => $"{x.Process} {x.Pid} {x.Protocol} {x.Local} {x.Remote} {x.State}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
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
  var path = "";
  if (!_packets.Running)
  {
   var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Captura Pktmon (*.etl)|*.etl", FileName = $"maestrini-network-{DateTime.Now:yyyyMMdd-HHmmss}.etl" };
   if (dialog.ShowDialog(this) != true) return;
   path = dialog.FileName;
  }
  _busy = true; PacketsButton.IsEnabled = false;
  try
  {
   if (_packets.Running) PacketStatus.Text = "Captura salva: " + await _packets.StopAsync();
   else { await _packets.StartAsync(path); PacketStatus.Text = "Capturando pacotes (128 MB circular): " + path; }
  }
  catch (Exception ex) { PacketStatus.Text = ex.Message; }
  finally { _busy = false; PacketsButton.IsEnabled = true; PacketsButton.Content = _packets.Running ? "Parar e salvar PCAPNG" : "Capturar pacotes…"; }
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
 private async void Window_Closing(object? sender, CancelEventArgs e)
 {
  if (_canClose) return;
  e.Cancel = true;
  if (_closing || _busy) return;
  _closing = true; IsEnabled = false;
  try
  {
   await Task.Run(_capture.Dispose);
   if (_packets.Running) PacketStatus.Text = "Captura salva: " + await _packets.StopAsync();
   _canClose = true; Close();
  }
  catch (Exception ex)
  {
   _closing = false; IsEnabled = true;
   if (_capture.CleanupPending) ShowCaptureError(ex);
   RefreshCaptureControls();
   MessageBox.Show(this, "Não foi possível encerrar a captura. Tente parar novamente antes de fechar.\n" + ex.Message, "Flow · Network");
  }
 }
}
