using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

namespace MaestriniDev.Tipografia.Apresentacao.Janelas;

public partial class JanelaComposicaoTipografica : Window
{
    private const string FiltroComposicao = "Composição tipográfica (*.composicao-tipografica)|*.composicao-tipografica";
    private readonly ObservableCollection<string> _camadas = new();
    private readonly RepositorioComposicaoTipografiaJson _repositorio = new();
    private CancellationTokenSource? _operacao;
    private bool _fechada;

    internal PerfilTipografia? PerfilResultante { get; private set; }

    public JanelaComposicaoTipografica()
    {
        InitializeComponent();
        ListaCamadas.ItemsSource = _camadas;
        ListaCamadas.SelectionChanged += (_, _) => AtualizarBotoes();
        Closed += (_, _) =>
        {
            _fechada = true;
            _operacao?.Cancel();
        };
        AtualizarBotoes();
    }

    private void AoAdicionar(object sender, RoutedEventArgs e)
    {
        var seletor = new OpenFileDialog { Filter = "Perfis JSON (*.json)|*.json", Multiselect = true };
        if (seletor.ShowDialog(this) != true) return;

        foreach (var arquivo in seletor.FileNames)
            if (!_camadas.Contains(arquivo, StringComparer.OrdinalIgnoreCase))
                _camadas.Add(arquivo);
        ListaCamadas.SelectedIndex = _camadas.Count - 1;
        AtualizarBotoes();
    }

    private async void AoAbrir(object sender, RoutedEventArgs e)
    {
        var seletor = new OpenFileDialog { Filter = FiltroComposicao };
        if (seletor.ShowDialog(this) == true)
            await ExecutarAsync(token => AbrirComposicaoAsync(seletor.FileName, token));
    }

    internal async Task AbrirComposicaoAsync(string arquivo, CancellationToken token = default)
    {
        var novasCamadas = await _repositorio.CarregarAsync(arquivo, token);
        token.ThrowIfCancellationRequested();
        _camadas.Clear();
        foreach (var camada in novasCamadas)
            _camadas.Add(camada);
        ListaCamadas.SelectedIndex = 0;
        AtualizarBotoes();
        Status.Text = "Composição aberta.";
    }

    private async void AoSalvar(object sender, RoutedEventArgs e)
    {
        var seletor = new SaveFileDialog
        {
            Filter = FiltroComposicao,
            DefaultExt = RepositorioComposicaoTipografiaJson.Extensao,
            FileName = "Composição tipográfica"
        };
        if (seletor.ShowDialog(this) != true) return;
        await ExecutarAsync(async token =>
        {
            await _repositorio.SalvarAsync(seletor.FileName, _camadas.ToArray(), token);
            if (!_fechada) Status.Text = "Composição salva.";
        });
    }

    private async void AoCarregarPerfil(object sender, RoutedEventArgs e)
    {
        await ExecutarAsync(async token =>
        {
            var perfil = await ResolverCamadasAsync(token);
            token.ThrowIfCancellationRequested();
            PerfilResultante = perfil;
            DialogResult = true;
        });
    }

    internal Task<PerfilTipografia> ResolverCamadasAsync(CancellationToken token = default) =>
        _repositorio.ResolverAsync(_camadas.ToArray(), token);

    private void AoSubir(object sender, RoutedEventArgs e) => MoverCamada(-1);

    private void AoDescer(object sender, RoutedEventArgs e) => MoverCamada(1);

    private void MoverCamada(int deslocamento)
    {
        var origem = ListaCamadas.SelectedIndex;
        var destino = origem + deslocamento;
        if (origem < 0 || destino < 0 || destino >= _camadas.Count) return;
        _camadas.Move(origem, destino);
        ListaCamadas.SelectedIndex = destino;
        AtualizarBotoes();
    }

    private void AoRemover(object sender, RoutedEventArgs e)
    {
        var indice = ListaCamadas.SelectedIndex;
        if (indice < 0) return;
        _camadas.RemoveAt(indice);
        ListaCamadas.SelectedIndex = Math.Min(indice, _camadas.Count - 1);
        AtualizarBotoes();
    }

    private void AtualizarBotoes()
    {
        var indice = ListaCamadas.SelectedIndex;
        BotaoSubir.IsEnabled = indice > 0;
        BotaoDescer.IsEnabled = indice >= 0 && indice < _camadas.Count - 1;
        BotaoRemover.IsEnabled = indice >= 0;
        BotaoSalvar.IsEnabled = BotaoCarregar.IsEnabled = _camadas.Count > 0;
    }

    private async Task ExecutarAsync(Func<CancellationToken, Task> acao)
    {
        if (_operacao is not null) return;
        using var cancelamento = new CancellationTokenSource();
        _operacao = cancelamento;
        Conteudo.IsEnabled = false;
        Status.Text = string.Empty;
        try { await acao(cancelamento.Token); }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested) { }
        catch (Exception erro)
        {
            if (!_fechada) Status.Text = erro.Message;
        }
        finally
        {
            _operacao = null;
            if (!_fechada) Conteudo.IsEnabled = true;
        }
    }
}
