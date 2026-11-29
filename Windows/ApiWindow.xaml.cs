using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MaestriniDev.Models;
using MaestriniDev.Services;
namespace MaestriniDev.Windows;
public partial class ApiWindow : Window
{
 private readonly NativeApiService _http = new();
 private CancellationTokenSource? _cancellation;
 private bool _closed;
 private bool _sync;
 private string? _queryError;
 private bool _storeAvailable = true;
 private ApiRequest? _loadedRequest;
 private string _rawResponse = "";
 private bool _canFormatResponse;
 private readonly NativeRequestStore _requestStore;
 private List<ApiRequest> _saved = [];
 private static ApiRequest? _sessionAuth;
 public ApiWindow() : this(new NativeRequestStore(NativeRequestStore.StorePath)) { }
 internal ApiWindow(NativeRequestStore requestStore)
 {
  _requestStore = requestStore;
  InitializeComponent();
  Apply(new ApiRequest());
  try { _saved = _requestStore.Load(); RefreshSaved(); }
  catch (Exception error) { _storeAvailable = false; StatusText.Text = "Não foi possível ler as chamadas. O arquivo existente será preservado: " + error.Message; }
  Closed += (_, _) => { _closed = true; _cancellation?.Cancel(); _http.Dispose(); };
 }
 private static string Selected(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
 private static void Select(ComboBox box, string value)
 {
  box.SelectedIndex = 0;
  foreach (ComboBoxItem item in box.Items) if (item.Content?.ToString() == value) { box.SelectedItem = item; return; }
 }
 private ApiRequest Capture()
 {
  if (_queryError is not null) throw new ArgumentException(_queryError);
  if (!int.TryParse(TimeoutBox.Text, out var timeout) || timeout < 0) throw new ArgumentException("Timeout deve ser um inteiro não negativo.");
  if (!int.TryParse(LatencyBox.Text, out var latency) || latency < 0) throw new ArgumentException("Latência deve ser um inteiro não negativo.");
  return new ApiRequest {
   Id = _loadedRequest?.Id ?? Guid.NewGuid(), Name = NameBox.Text.Trim(), Description = DescriptionBox.Text,
   Method = Selected(MethodBox), Url = UrlBox.Text.Trim(), Headers = HeadersBox.Text,
   Auth = Selected(AuthBox), Token = TokenBox.Password, Username = UsernameBox.Text, Password = PasswordInput.Password,
   ApiKeyName = KeyNameBox.Text, ApiKey = KeyValueBox.Password, Payload = Selected(PayloadBox), Body = BodyBox.Text,
   FilePath = FileBox.Text, FileField = FileFieldBox.Text, TimeoutMs = timeout, LatencyMs = latency, FollowRedirects = RedirectBox.IsChecked == true
  };
 }
 private void Apply(ApiRequest request)
 {
  Select(MethodBox, request.Method); UrlBox.Text = request.Url; HeadersBox.Text = request.Headers;
  Select(AuthBox, request.Auth); TokenBox.Password = request.Token; UsernameBox.Text = request.Username;
  PasswordInput.Password = request.Password; KeyNameBox.Text = request.ApiKeyName; KeyValueBox.Password = request.ApiKey;
  Select(PayloadBox, request.Payload); BodyBox.Text = request.Body; FileBox.Text = request.FilePath; FileFieldBox.Text = request.FileField;
  TimeoutBox.Text = request.TimeoutMs.ToString(); LatencyBox.Text = request.LatencyMs.ToString(); RedirectBox.IsChecked = request.FollowRedirects;
  NameBox.Text = request.Name; DescriptionBox.Text = request.Description;
 }
 private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync(saveResponse: false);
 private async void SendSave_Click(object sender, RoutedEventArgs e) => await SendAsync(saveResponse: true);
 private async Task SendAsync(bool saveResponse)
 {
  if (_cancellation != null) return;
  ApiRequest input;
  try { input = Capture(); } catch (Exception error) { StatusText.Text = error.Message; return; }
  string? destinationPath = null;
  if (saveResponse)
  {
   var dialog = new SaveFileDialog { FileName = "response.bin", Filter = "Todos os arquivos (*.*)|*.*", OverwritePrompt = true };
   if (dialog.ShowDialog(this) != true) return;
   destinationPath = dialog.FileName;
  }
  using var pending = new CancellationTokenSource(); _cancellation = pending;
  SendButton.IsEnabled = false; SendSaveButton.IsEnabled = false; CancelButton.IsEnabled = true; StatusText.Foreground = Brushes.LightSkyBlue;
  StatusText.Text = "Enviando requisição..."; ResponseBox.Clear(); ResponseHeadersBox.Clear(); JsonTree.Items.Clear(); FooterText.Text = ""; _rawResponse = ""; _canFormatResponse = false;
  try
  {
   var response = await _http.SendAsync(input, pending.Token, destinationPath);
   if (_closed) return;
   _canFormatResponse = !response.IsBinary && !response.IsTruncated && !response.HasRemainingContentEncoding;
   _rawResponse = response.Body; ResponseBox.Text = _canFormatResponse ? Pretty(response.Body) : response.Body; ResponseHeadersBox.Text = response.Headers;
   StatusText.Text = $"{response.Status} {response.StatusText} · {response.DurationMs:N0} ms";
   StatusText.Foreground = response.Status is >= 200 and < 300 ? Brushes.LightGreen : Brushes.Orange;
   FooterText.Text = $"{response.Bytes:N0} bytes · {input.Method} · Transporte .NET";
   if (response.SavedBytes is long savedBytes) FooterText.Text += $" · {savedBytes:N0} bytes salvos";
   if (response.IsBinary) FooterText.Text += " · Corpo binário sem prévia textual";
   if (response.HasRemainingContentEncoding) FooterText.Text += " · Codificação HTTP pendente, sem prévia textual";
   if (response.IsTruncated) FooterText.Text += " · Corpo truncado na prévia";
   if (response.UsedCharsetFallback) FooterText.Text += " · Charset não suportado, prévia em UTF-8";
   if (response.RedirectNotice is string redirectNotice) FooterText.Text += " · " + redirectNotice;
   if (_canFormatResponse) PopulateTree(response.Body);
  }
  catch (OperationCanceledException) { if (!_closed) StatusText.Text = pending.IsCancellationRequested ? "Cancelado pelo usuário." : "Tempo limite excedido."; }
  catch (Exception error) { if (!_closed) { StatusText.Text = "Não foi possível concluir a chamada: " + error.Message; StatusText.Foreground = Brushes.Salmon; } }
  finally { _cancellation = null; if (!_closed) { SendButton.IsEnabled = true; SendSaveButton.IsEnabled = true; CancelButton.IsEnabled = false; } }
 }
 private void Cancel_Click(object sender, RoutedEventArgs e) => _cancellation?.Cancel();
 private void Close_Click(object sender, RoutedEventArgs e) => Close();
 private void Url_Changed(object sender, TextChangedEventArgs e)
 {
  if (_sync || QueryBox == null) return;
  if (_queryError is not null && StatusText != null) StatusText.Text = "URL atualizada.";
  _queryError = null;
  try
  {
   _sync = true;
   QueryBox.Text = IsHttpUrl(UrlBox.Text) ? QueryParameterEditor.Read(UrlBox.Text) : "";
  }
  finally { _sync = false; }
 }
 private void Query_Changed(object sender, TextChangedEventArgs e)
 {
  if (_sync || UrlBox == null || !IsHttpUrl(UrlBox.Text)) return;
  try
  {
   _sync = true;
   UrlBox.Text = QueryParameterEditor.Apply(UrlBox.Text, QueryBox.Text);
   if (_queryError is not null) StatusText.Text = "Parâmetros atualizados.";
   _queryError = null;
  }
  catch (ArgumentException error)
  {
   _queryError = error.Message;
   StatusText.Text = error.Message;
  }
  finally { _sync = false; }
 }
 private static bool IsHttpUrl(string url) =>
  Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
 private void File_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog(); if (dialog.ShowDialog(this) == true) FileBox.Text = dialog.FileName; }
 private void RemoveFile_Click(object sender, RoutedEventArgs e) => FileBox.Clear();
 private void FormatBody_Click(object sender, RoutedEventArgs e) { try { using var doc = JsonDocument.Parse(BodyBox.Text); BodyBox.Text = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }); } catch (JsonException) { StatusText.Text = "O body não é JSON válido."; } }
 private static string Pretty(string text) { try { using var doc = JsonDocument.Parse(text); return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }); } catch (JsonException) { return text; } }
 private void Raw_Click(object sender, RoutedEventArgs e) => ResponseBox.Text = _rawResponse;
 private void FormatResponse_Click(object sender, RoutedEventArgs e) { if (_canFormatResponse) ResponseBox.Text = Pretty(_rawResponse); }
 private void Clear_Click(object sender, RoutedEventArgs e) { _rawResponse = ""; _canFormatResponse = false; ResponseBox.Clear(); ResponseHeadersBox.Clear(); JsonTree.Items.Clear(); FooterText.Text = ""; StatusText.Text = "Pronto"; }
 private void Copy_Click(object sender, RoutedEventArgs e) { try { if (ResponseBox.Text.Length > 0) Clipboard.SetText(ResponseBox.Text); } catch (Exception error) { StatusText.Text = "Falha ao copiar: " + error.Message; } }
 private void PasteCurl_Click(object sender, RoutedEventArgs e) { try { CurlBox.Text = Clipboard.GetText(); } catch (Exception error) { StatusText.Text = "Falha ao colar: " + error.Message; } }
 private void ImportCurl_Click(object sender, RoutedEventArgs e)
 {
  try { var request = CurlImporter.Parse(CurlBox.Text); if (!MethodBox.Items.Cast<ComboBoxItem>().Any(item => item.Content.ToString() == request.Method)) throw new ArgumentException("Método HTTP não suportado pela interface."); Apply(request); _loadedRequest = null; StatusText.Text = "cURL importado. Revise os campos antes de enviar."; }
  catch (Exception error) { StatusText.Text = error.Message; }
 }
 private void SaveAuth_Click(object sender, RoutedEventArgs e) { _sessionAuth = new ApiRequest { Auth = Selected(AuthBox), Token = TokenBox.Password, Username = UsernameBox.Text, Password = PasswordInput.Password, ApiKeyName = KeyNameBox.Text, ApiKey = KeyValueBox.Password }; StatusText.Text = "Auth guardada apenas na memória desta sessão."; }
 private void ApplyAuth_Click(object sender, RoutedEventArgs e)
 {
  if (_sessionAuth is not ApiRequest auth) { StatusText.Text = "Nenhuma autenticação global nesta sessão."; return; }
  Select(AuthBox, auth.Auth); TokenBox.Password = auth.Token; UsernameBox.Text = auth.Username; PasswordInput.Password = auth.Password; KeyNameBox.Text = auth.ApiKeyName; KeyValueBox.Password = auth.ApiKey;
 }
 private void ClearAuth_Click(object sender, RoutedEventArgs e) { _sessionAuth = null; StatusText.Text = "Autenticação global removida da sessão."; }
 private void RefreshSaved() { SavedList.ItemsSource = null; SavedList.ItemsSource = _saved; }
 private void Save(bool update)
 {
  try {
   if (!_storeAvailable) throw new InvalidOperationException("Armazenamento indisponível; corrija o arquivo antes de salvar.");
   if (update && _loadedRequest == null) throw new ArgumentException("Abra uma chamada salva antes de atualizar.");
   var request = Capture(); if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Informe o nome da chamada.");
   if (!update) request.Id = Guid.NewGuid();
   _saved = update
       ? _requestStore.Update(_loadedRequest!, request)
       : _requestStore.Add(request);
   _loadedRequest = request; RefreshSaved();
   StatusText.Text = "Chamada salva e protegida pela conta atual do Windows. Token, senha e valor da API Key ficam na sessão.";
  } catch (NativeRequestConflictException error) { RefreshAfterConflict(error); }
  catch (Exception error) { StatusText.Text = "Falha ao salvar: " + error.Message; }
 }
 private void SaveNew_Click(object sender, RoutedEventArgs e) => Save(false);
 private void Update_Click(object sender, RoutedEventArgs e) => Save(true);
 private void Load_Click(object sender, RoutedEventArgs e) { if (SavedList.SelectedItem is ApiRequest request) { Apply(request); _loadedRequest = request; StatusText.Text = "Chamada carregada: " + request.Name; } }
 private void Delete_Click(object sender, RoutedEventArgs e)
 {
  if (SavedList.SelectedItem is not ApiRequest request) return;
  try
  {
   _saved = _requestStore.Delete(request);
   if (_loadedRequest?.Id == request.Id) _loadedRequest = null;
   RefreshSaved();
   StatusText.Text = "Chamada excluída.";
  }
  catch (NativeRequestConflictException error) { RefreshAfterConflict(error); }
  catch (Exception error) { StatusText.Text = "Falha ao excluir: " + error.Message; }
 }
 private void RefreshAfterConflict(NativeRequestConflictException error)
 {
  _loadedRequest = null;
  try
  {
   _saved = _requestStore.Load();
   RefreshSaved();
   StatusText.Text = error.Message + " Abra a versão atual ou salve a edição como nova chamada.";
  }
  catch (Exception reloadError) { StatusText.Text = error.Message + " Falha ao recarregar: " + reloadError.Message; }
 }
 private void PopulateTree(string body)
 {
  try { using var doc = JsonDocument.Parse(body); JsonTree.Items.Add(Node("Resposta", doc.RootElement.Clone())); }
  catch (JsonException) { JsonTree.Items.Add(new TreeViewItem { Header = "A resposta não é JSON." }); }
 }
 private static TreeViewItem Node(string label, JsonElement value)
 {
  var container = value.ValueKind is JsonValueKind.Array or JsonValueKind.Object;
  var node = new TreeViewItem { Header = container ? $"{label} {(value.ValueKind == JsonValueKind.Array ? "[]" : "{}")}" : $"{label}: {value.GetRawText()}" };
  if (!container) return node;
  node.Items.Add(new TreeViewItem { Header = "..." });
  node.Expanded += LoadFirstPage;
  return node;

  void LoadFirstPage(object sender, RoutedEventArgs e)
  {
   if (e.OriginalSource != node) return;
   node.Expanded -= LoadFirstPage;
   node.Items.Clear();
   var pages = JsonResponseTree.Pages(value).GetEnumerator();
   var hasPage = pages.MoveNext();
   var more = new Button { Content = "Mostrar mais itens" };
   var moreItem = new TreeViewItem { Header = more };
   more.Click += (_, _) =>
   {
    node.Items.Remove(moreItem);
    AppendPage();
   };
   AppendPage();

   void AppendPage()
   {
    if (hasPage)
    {
     foreach (var (childLabel, childValue) in pages.Current)
      node.Items.Add(Node(childLabel, childValue));
     hasPage = pages.MoveNext();
    }
    if (hasPage) node.Items.Add(moreItem);
    else pages.Dispose();
   }
  }
 }
}
