using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.Win32;
using MaestriniDev.Services;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Apresentacao.AvalonEdit;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;
using MaestriniDev.Tipografia.Dominio.QuebraCabecaRegex;
using MaestriniDev.Tipografia.Infraestrutura;
using MaestriniDev.Tipografia.Infraestrutura.Persistencia;

namespace MaestriniDev.Tipografia.Apresentacao.Janelas;

/// <summary>
/// Tela completa para o usuário configurar todo o sistema de tipografia (categorias,
/// estilos, mapeamento Roslyn e regras manuais) e testar ao vivo no editor abaixo.
/// </summary>
public partial class JanelaConfiguracaoTipografia : Window
{
    private const string OpcaoPadrao = "(Padrão)";
    private const string OpcaoNenhum = "(Nenhum / Não mapear)";

    private static readonly string CaminhoPerfilPadrao = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "TipografiaPerfil.json");

    private static readonly (string Nome, string Hex)[] PaletaCores =
    [
        ("Branco", "#FFFFFF"),
        ("Texto suave", "#E8F0FA"),
        ("Azul claro", "#56CCF2"),
        ("Azul", "#387FF8"),
        ("Roxo", "#D8A2FF"),
        ("Verde", "#8DE6A6"),
        ("Âmbar", "#FFCA7A"),
        ("Laranja", "#FF9651"),
        ("Rosa", "#FF7F90"),
        ("Vermelho", "#FF5555"),
        ("Cinza", "#94A8C2")
    ];

    private static readonly string CodigoExemploCSharp = """"
        #region Exemplo para teste de tipografia Roslyn
        using System;
        using System.Collections.Generic;

        namespace MinhaAplicacao.Dominio;

        /// <summary>
        /// Comentário de documentação XML para testar a categoria dedicada.
        /// </summary>
        [Obsolete("Exemplo de atributo C#")]
        public interface IRepositorioPedido<TEntidade>
        {
            TEntidade? BuscarPorId(int id);
        }

        public record ResumoPedido(int Numero, decimal ValorTotal);

        public enum StatusPedido { Aberto, Pago, Cancelado }

        /*
         * Comentário de bloco multilinha.
         * TODO: Verificar desempenho do parser com strings multilinha.
         * FIXME: Ajustar destaque de marcadores dentro de comentários.
         */
        public sealed class ServicoPedido : IRepositorioPedido<ResumoPedido>
        {
            private const decimal TaxaPadrao = 0.15m;
            private readonly List<ResumoPedido> _itens = new();

            public string Descricao { get; set; } = "String literal comum";

            public ResumoPedido? BuscarPorId(int id)
            {
                // Comentário de linha com HACK para teste manual
                if (id <= 0)
                    return null;

                var mensagem = $"Buscando pedido #{id} com taxa {TaxaPadrao}";
                var textoMultilinha = """
                    Texto em raw string literal
                    ocupando várias linhas no editor.
                    """;

                Console.WriteLine(mensagem + textoMultilinha);
                return _itens.Find(item => item.Numero == id);
            }
        }
        #endregion
        """";

    private readonly RepositorioPerfilTipografiaJson _repositorio = new();
    private readonly List<BlocoQuebraCabecaRegex> _blocosQuebraCabeca = new();
    private readonly List<(CheckBox Caixa, string[] Codigos)> _caixasLinguagemRegra = new();
    private PerfilTipografia _perfil;
    private readonly bool _recebeuPerfilInicial;
    private IntegradorEditorAvalonEdit? _integrador;
    private bool _carregandoCampos;
    private bool _atualizandoLinguagensRegra;
    private string _nomeLinguagemAlvo = "C#";
    private string _linguagemAlvo = "CS";

    public event EventHandler<PerfilTipografia>? PerfilSalvo;
    public event EventHandler<PerfilTipografia>? PerfilAplicado;

    internal void HabilitarAplicacaoNoEditor(string linguagem, string texto)
    {
        var alvo = NoteLanguages.Get(linguagem);
        _linguagemAlvo = alvo.Id;
        _nomeLinguagemAlvo = alvo.Label;
        BotaoAplicarNoEditor.Content = $"Aplicar ao editor {_nomeLinguagemAlvo}";
        BotaoDefinirPadrao.Content = $"Usar como padrão {_nomeLinguagemAlvo}";
        BotaoDesativarPadrao.Content = $"Desativar padrão {_nomeLinguagemAlvo}";
        BotaoAplicarNoEditor.Visibility = Visibility.Visible;
        BotaoDefinirPadrao.Visibility = Visibility.Visible;
        BotaoDesativarPadrao.Visibility = Visibility.Visible;
        if (linguagem != "CS")
        {
            ComboLinguagemTeste.SelectedItem = linguagem;
            EditorTeste.Text = texto;
        }
    }

    private void AoAplicarNoEditor(object sender, RoutedEventArgs e)
    {
        PerfilAplicado?.Invoke(this, _perfil);
        ExibirFeedback($"Perfil aplicado a {_nomeLinguagemAlvo} nesta janela do editor.", ehErro: false);
    }

    private async void AoAlterarPadrao(object sender, RoutedEventArgs e)
    {
        var definir = ReferenceEquals(sender, BotaoDefinirPadrao);
        if (definir && _carregandoPerfilPadrao)
        {
            ExibirFeedback("Aguarde o carregamento do perfil salvo.", ehErro: true);
            return;
        }

        var perfil = definir ? _perfil.Clonar(_perfil.Nome) : null;
        BotaoAplicarNoEditor.IsEnabled = BotaoDefinirPadrao.IsEnabled = BotaoDesativarPadrao.IsEnabled = false;
        try
        {
            await _repositorio.DefinirPadraoAsync(RepositorioPerfilTipografiaJson.CaminhoPadrao(_linguagemAlvo), _linguagemAlvo, perfil);
            if (_integrador is null) return;
            if (perfil is not null) PerfilAplicado?.Invoke(this, perfil);
            ExibirFeedback(definir
                ? $"Perfil aplicado e salvo como padrão de {_nomeLinguagemAlvo}."
                : $"Padrão de {_nomeLinguagemAlvo} desativado para as próximas janelas.", ehErro: false);
        }
        catch (Exception erro)
        {
            if (_integrador is not null)
                ExibirFeedback($"Não foi possível atualizar o perfil padrão: {erro.Message}", ehErro: true);
        }
        finally
        {
            BotaoAplicarNoEditor.IsEnabled = BotaoDefinirPadrao.IsEnabled = BotaoDesativarPadrao.IsEnabled = true;
        }
    }

    public PerfilTipografia PerfilAtual => _perfil;

    public JanelaConfiguracaoTipografia(PerfilTipografia? perfilInicial = null)
    {
        InitializeComponent();

        _recebeuPerfilInicial = perfilInicial is not null;
        _perfil = perfilInicial ?? FabricaPerfilTipografia.CriarPadraoRoslynCompleto();

        PreencherControlesFixos();
        MontarPaletaCores();
        MontarSeletorLinguagensRegra();

        EditorTeste.Text = CodigoExemploCSharp;
        _integrador = new IntegradorEditorAvalonEdit(
            EditorTeste,
            () => ComboLinguagemTeste.SelectedItem?.ToString() ?? "C#",
            _perfil);

        _integrador.Coordenador.ClassificacaoAtualizada += AoReceberClassificacaoTeste;
        EditorTeste.TextChanged += (_, _) => LimparStatusAnalise();

        Loaded += AoCarregarJanela;
        Closed += (_, _) =>
        {
            if (_integrador != null)
            {
                _integrador.Coordenador.ClassificacaoAtualizada -= AoReceberClassificacaoTeste;
                _integrador.Dispose();
                _integrador = null;
            }
        };

        AtualizarInterfaceCompleta(atualizarEditor: false);
    }

    private bool _perfilPadraoIlegivel;
    private bool _carregandoPerfilPadrao;

    private async void AoCarregarJanela(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(CaminhoPerfilPadrao))
            return;

        _carregandoPerfilPadrao = true;
        try
        {
            var carregado = await _repositorio.CarregarAsync(CaminhoPerfilPadrao);
            if (carregado != null && !_recebeuPerfilInicial)
            {
                _perfil = carregado;
                _integrador?.DefinirPerfil(_perfil);
                AtualizarInterfaceCompleta();
                ExibirFeedback($"Perfil carregado automaticamente de: {CaminhoPerfilPadrao}", ehErro: false);
            }
        }
        catch (Exception erro)
        {
            _perfilPadraoIlegivel = true;
            ExibirFeedback($"Não foi possível carregar o perfil salvo: {erro.Message}", ehErro: true);
        }
        finally { _carregandoPerfilPadrao = false; }
    }

    private void PreencherControlesFixos()
    {
        ComboCategoriaGrupo.ItemsSource = Enum.GetValues<GrupoCategoria>();
        ComboRegraRegiao.ItemsSource = Enum.GetValues<RegiaoCodigo>();

        ComboFamiliaFonte.Items.Add(OpcaoPadrao);
        ComboRegraFamiliaFonte.Items.Add(OpcaoPadrao);
        foreach (var fonte in Fonts.SystemFontFamilies.OrderBy(f => f.Source))
        {
            ComboFamiliaFonte.Items.Add(fonte.Source);
            ComboRegraFamiliaFonte.Items.Add(fonte.Source);
        }

        ComboTamanhoFonte.Items.Add(OpcaoPadrao);
        ComboRegraTamanhoFonte.Items.Add(OpcaoPadrao);
        foreach (var tamanho in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 24, 28, 32, 40, 48 })
        {
            var textoTamanho = tamanho.ToString(CultureInfo.InvariantCulture);
            ComboTamanhoFonte.Items.Add(textoTamanho);
            ComboRegraTamanhoFonte.Items.Add(textoTamanho);
        }

        ComboPesoFonte.Items.Add(OpcaoPadrao);
        ComboRegraPesoFonte.Items.Add(OpcaoPadrao);
        foreach (var peso in new[] { "Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black" })
        {
            ComboPesoFonte.Items.Add(peso);
            ComboRegraPesoFonte.Items.Add(peso);
        }

        ComboRegraFamiliaFonte.Text = OpcaoPadrao;
        ComboRegraTamanhoFonte.Text = OpcaoPadrao;
        ComboRegraPesoFonte.SelectedItem = OpcaoPadrao;

        foreach (var linguagem in new[] { "C#", ".cs" }.Concat(NoteLanguages.All.Select(item => item.Id)))
            ComboLinguagemTeste.Items.Add(linguagem);
        ComboLinguagemTeste.SelectedIndex = 0;

        PreencherControlesOrdenacao();
        PreencherControlesQuebraCabeca();
    }

    private void PreencherControlesOrdenacao()
    {
        OpcaoEnum<CriterioOrdenacaoListagem>[] opcoes =
        [
            new(CriterioOrdenacaoListagem.Categoria, "Organizar por: Categoria / Grupo"),
            new(CriterioOrdenacaoListagem.Cor, "Organizar por: Cor (#Hex)"),
            new(CriterioOrdenacaoListagem.Fonte, "Organizar por: Fonte"),
            new(CriterioOrdenacaoListagem.Tamanho, "Organizar por: Tamanho"),
            new(CriterioOrdenacaoListagem.Tipo, "Organizar por: Tipo / Nome"),
            new(CriterioOrdenacaoListagem.Prioridade, "Organizar por: Prioridade")
        ];

        ComboOrdenacaoAba1.ItemsSource = opcoes;
        ComboOrdenacaoAba1.SelectedIndex = 0;

        ComboOrdenacaoAba2.ItemsSource = opcoes;
        ComboOrdenacaoAba2.SelectedIndex = 0;

        ComboOrdenacaoAba3.ItemsSource = opcoes;
        ComboOrdenacaoAba3.SelectedIndex = 0;
    }

    private static CriterioOrdenacaoListagem ObterOrdenacaoSelecionada(ComboBox? combo) =>
        (combo?.SelectedItem as OpcaoEnum<CriterioOrdenacaoListagem>)?.Valor
        ?? CriterioOrdenacaoListagem.Categoria;

    private void AoAlterarOrdenacaoAba1(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded || ListaCategorias.ItemsSource != null)
            AtualizarListaCategorias();
    }

    private void AoAlterarOrdenacaoAba2(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded || ListaElementosRoslyn.ItemsSource != null)
            AtualizarListaElementosRoslyn();
    }

    private void AoAlterarOrdenacaoAba3(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded || ListaRegrasManuais.ItemsSource != null)
            AtualizarListaRegrasManuais();
    }

    private void PreencherControlesQuebraCabeca()
    {
        ComboGrupoPeca.ItemsSource = new OpcaoGrupoPeca[]
        {
            new(null, "Todos os grupos"),
            new(GrupoPecaRegex.TextoELiterais, "Texto e Literais"),
            new(GrupoPecaRegex.Caracteres, "Caracteres"),
            new(GrupoPecaRegex.EspacosEQuebras, "Espaços e Quebras"),
            new(GrupoPecaRegex.Pontos, "Pontos"),
            new(GrupoPecaRegex.Simbolos, "Símbolos"),
            new(GrupoPecaRegex.Delimitadores, "Delimitadores"),
            new(GrupoPecaRegex.Operadores, "Operadores"),
            new(GrupoPecaRegex.Posicoes, "Posições / Âncoras"),
            new(GrupoPecaRegex.PadroesProntos, "Padrões Prontos"),
            new(GrupoPecaRegex.Referencias, "Referências de Grupo")
        };
        ComboGrupoPeca.SelectedIndex = 0;

        ComboOperadorPeca.ItemsSource = new OpcaoEnum<OperadorCombinacaoPeca>[]
        {
            new(OperadorCombinacaoPeca.SeguidoDe, "Seguido de (+)"),
            new(OperadorCombinacaoPeca.Ou, "OU (|)")
        };
        ComboOperadorPeca.SelectedIndex = 0;

        ComboQuantificadorPeca.ItemsSource = new OpcaoEnum<TipoQuantificadorRegex>[]
        {
            new(TipoQuantificadorRegex.UmaVez, "1 vez"),
            new(TipoQuantificadorRegex.Opcional, "Opcional (?)"),
            new(TipoQuantificadorRegex.ZeroOuMais, "0 ou mais (*)"),
            new(TipoQuantificadorRegex.UmOuMais, "1 ou mais (+)"),
            new(TipoQuantificadorRegex.Exatamente, "Exatamente N"),
            new(TipoQuantificadorRegex.Entre, "Entre N e M"),
            new(TipoQuantificadorRegex.NoMinimo, "No mínimo N"),
            new(TipoQuantificadorRegex.NoMaximo, "No máximo N")
        };
        ComboQuantificadorPeca.SelectedIndex = 0;

        ComboEnvoltorioPeca.ItemsSource = new OpcaoEnum<TipoEnvoltorioRegex>[]
        {
            new(TipoEnvoltorioRegex.Nenhum, "Nenhum"),
            new(TipoEnvoltorioRegex.GrupoNaoCapturante, "Grupo (?:...)"),
            new(TipoEnvoltorioRegex.GrupoCaptura, "Captura (...)"),
            new(TipoEnvoltorioRegex.GrupoCapturaNomeado, "Captura nomeada (?<nome>...)"),
            new(TipoEnvoltorioRegex.GrupoAtomico, "Grupo atômico (?>...)"),
            new(TipoEnvoltorioRegex.ExigirAFrente, "Exigir à frente (?=...)"),
            new(TipoEnvoltorioRegex.ProibirAFrente, "Proibir à frente (?!...)"),
            new(TipoEnvoltorioRegex.ExigirAtras, "Exigir atrás (?<=...)"),
            new(TipoEnvoltorioRegex.ProibirAtras, "Proibir atrás (?<!...)"),
            new(TipoEnvoltorioRegex.IgnorandoMaiusculas, "Ignorar maiúsculas (?i:...)"),
            new(TipoEnvoltorioRegex.DiferenciandoMaiusculas, "Diferenciar maiúsculas (?-i:...)")
        };
        ComboEnvoltorioPeca.SelectedIndex = 0;

        AtualizarPecasDisponiveisNoSelect();
    }

    private void MontarPaletaCores()
    {
        PreencherPaletaNoPainel(PainelPaletaCores, CampoCorHex);
        PreencherPaletaNoPainel(PainelPaletaCoresRegra, CampoRegraCorHex);
    }

    private void MontarSeletorLinguagensRegra()
    {
        PainelLinguagensRegra.Children.Clear();
        _caixasLinguagemRegra.Clear();

        (string Rotulo, string[] Codigos)[] grupos =
        [
            ("C#", ["CS", "C#", ".cs"]),
            ("JS", ["JS"]),
            ("TS", ["TS"]),
            ("JSX", ["JSX"]),
            ("TSX", ["TSX"]),
            ("JSON", ["JSON"]),
            ("CSS", ["CSS"]),
            ("Markdown", ["Markdown", ".md"])
        ];

        foreach (var (rotulo, codigos) in grupos)
        {
            var caixa = new CheckBox
            {
                Content = rotulo,
                Foreground = new SolidColorBrush(Color.FromRgb(232, 240, 250)),
                FontSize = 11,
                Margin = new Thickness(0, 0, 10, 4),
                IsChecked = rotulo == "C#"
            };

            caixa.Checked += (_, _) => SincronizarTextoLinguagensDasCaixas();
            caixa.Unchecked += (_, _) => SincronizarTextoLinguagensDasCaixas();
            PainelLinguagensRegra.Children.Add(caixa);
            _caixasLinguagemRegra.Add((caixa, codigos));
        }
    }

    private void SincronizarTextoLinguagensDasCaixas()
    {
        if (_atualizandoLinguagensRegra)
            return;

        _atualizandoLinguagensRegra = true;
        try
        {
            var selecionadas = _caixasLinguagemRegra
                .Where(item => item.Caixa.IsChecked == true)
                .SelectMany(item => item.Codigos)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            CampoRegraLinguagens.Text = string.Join(", ", selecionadas);
        }
        finally
        {
            _atualizandoLinguagensRegra = false;
        }
    }

    private void SincronizarCaixasLinguagensDoTexto(string? texto)
    {
        _atualizandoLinguagensRegra = true;
        try
        {
            var lista = new HashSet<string>(
                (texto ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);

            foreach (var (caixa, codigos) in _caixasLinguagemRegra)
                caixa.IsChecked = codigos.Any(c => lista.Contains(c));
        }
        finally
        {
            _atualizandoLinguagensRegra = false;
        }
    }

    private static void PreencherPaletaNoPainel(WrapPanel painel, TextBox campoDestino)
    {
        painel.Children.Clear();

        foreach (var (nome, hex) in PaletaCores)
        {
            var pincel = ConversorEstiloWpf.ConverterCor(hex) ?? Brushes.Transparent;
            var botao = new Button
            {
                Width = 26,
                Height = 24,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 6),
                Background = pincel,
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(1),
                ToolTip = $"{nome} ({hex})"
            };

            var corEscolhida = hex;
            botao.Click += (_, _) => campoDestino.Text = corEscolhida;
            painel.Children.Add(botao);
        }
    }

    private void AtualizarInterfaceCompleta(bool atualizarEditor = true)
    {
        _carregandoCampos = true;
        try
        {
            CampoNomePerfil.Text = _perfil.Nome;
            CaixaUsarRoslyn.IsChecked = _perfil.UsarAnaliseRoslyn;
        }
        finally
        {
            _carregandoCampos = false;
        }

        AtualizarListaCategorias();
        AtualizarListaElementosRoslyn();
        AtualizarListaRegrasManuais();
        AtualizarCombosDeCategorias();
        if (atualizarEditor)
            AtualizarEditorTeste();
    }

    private void AtualizarListaCategorias(string? idSelecionar = null)
    {
        var selecionadoAnterior = idSelecionar ?? (ListaCategorias.SelectedItem as ItemListaCategoria)?.Id;
        var criterio = ObterOrdenacaoSelecionada(ComboOrdenacaoAba1);

        var projetados = _perfil.Categorias
            .Select(c =>
            {
                var estilo = _perfil.ObterEstiloEfetivo(c.Id);
                var corHex = estilo?.CorHex ?? string.Empty;
                var fonte = estilo?.FamiliaFonte ?? string.Empty;
                var tamanho = estilo?.TamanhoFonte ?? 0;
                var cor = ConversorEstiloWpf.ConverterCor(corHex) ?? Brushes.Transparent;

                var detalhes = new List<string> { c.Grupo.ToString() };
                if (!string.IsNullOrEmpty(corHex)) detalhes.Add(corHex);
                if (!string.IsNullOrEmpty(fonte)) detalhes.Add(fonte);
                if (tamanho > 0) detalhes.Add($"{tamanho:0.#}pt");
                if (!c.Ativa) detalhes.Add("Inativa");

                return (
                    Definicao: c,
                    CorHex: corHex,
                    Fonte: fonte,
                    Tamanho: tamanho,
                    Item: new ItemListaCategoria(c.Id.Valor, c.NomeExibicao, string.Join(" · ", detalhes), cor)
                );
            });

        var ordenados = criterio switch
        {
            CriterioOrdenacaoListagem.Cor => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.CorHex) ? 1 : 0)
                .ThenBy(x => x.CorHex, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Fonte => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.Fonte) ? 1 : 0)
                .ThenBy(x => x.Fonte, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tamanho => projetados
                .OrderByDescending(x => x.Tamanho)
                .ThenBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tipo => projetados
                .OrderBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Prioridade => projetados
                .OrderByDescending(x => x.Definicao.Prioridade)
                .ThenBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase),
            _ => projetados
                .OrderBy(x => (int)x.Definicao.Grupo)
                .ThenBy(x => x.Definicao.NomeExibicao, StringComparer.OrdinalIgnoreCase)
        };

        var itens = ordenados.Select(x => x.Item).ToList();

        TextoContagemCategorias.Text = $"Categorias ({itens.Count})";
        ListaCategorias.ItemsSource = itens;

        if (selecionadoAnterior != null)
        {
            var correspondente = itens.FirstOrDefault(i =>
                string.Equals(i.Id, selecionadoAnterior, StringComparison.OrdinalIgnoreCase));
            if (correspondente != null)
                ListaCategorias.SelectedItem = correspondente;
        }

        if (ListaCategorias.SelectedItem == null && itens.Count > 0)
            ListaCategorias.SelectedIndex = 0;
        else if (itens.Count == 0)
            LimparFormularioCategoria();
    }

    private void AtualizarCombosDeCategorias()
    {
        var ids = _perfil.Categorias
            .OrderBy(c => c.NomeExibicao, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Id.Valor)
            .ToList();

        var selecionadoRoslyn = ComboCategoriaParaRoslyn.SelectedItem?.ToString();
        ComboCategoriaParaRoslyn.Items.Clear();
        ComboCategoriaParaRoslyn.Items.Add(OpcaoNenhum);
        foreach (var id in ids)
            ComboCategoriaParaRoslyn.Items.Add(id);

        if (selecionadoRoslyn != null && ComboCategoriaParaRoslyn.Items.Contains(selecionadoRoslyn))
            ComboCategoriaParaRoslyn.SelectedItem = selecionadoRoslyn;
        else
            ComboCategoriaParaRoslyn.SelectedIndex = 0;

        var selecionadoRegra = ComboRegraCategoria.SelectedItem?.ToString();
        ComboRegraCategoria.Items.Clear();
        foreach (var id in ids)
            ComboRegraCategoria.Items.Add(id);

        if (selecionadoRegra != null && ComboRegraCategoria.Items.Contains(selecionadoRegra))
            ComboRegraCategoria.SelectedItem = selecionadoRegra;
        else if (ComboRegraCategoria.Items.Count > 0)
            ComboRegraCategoria.SelectedIndex = 0;
    }

    private void AtualizarListaElementosRoslyn()
    {
        var selecionadosAnteriores = ListaElementosRoslyn.SelectedItems
            .OfType<ItemElementoRoslyn>()
            .Select(i => i.Elemento)
            .ToHashSet();

        var filtro = CampoFiltroRoslyn.Text?.Trim() ?? string.Empty;
        var criterio = ObterOrdenacaoSelecionada(ComboOrdenacaoAba2);

        var projetados = Enum.GetValues<ElementoSintaticoCSharp>()
            .Select(e =>
            {
                var nomeAmigavel = ObterNomeAmigavelElemento(e);
                var nomeTecnico = e.ToString();
                var temCategoria = _perfil.MapeamentosRoslyn.TryGetValue(e, out var categoriaId);
                var vinculada = temCategoria ? categoriaId.Valor : "Não mapeado";
                var definicao = temCategoria ? _perfil.ObterCategoria(categoriaId) : null;
                var estilo = temCategoria ? _perfil.ObterEstiloEfetivo(categoriaId) : null;
                var corHex = estilo?.CorHex ?? string.Empty;
                var fonte = estilo?.FamiliaFonte ?? string.Empty;
                var tamanho = estilo?.TamanhoFonte ?? 0;
                var prioridade = definicao?.Prioridade ?? -1;
                var amostra = ConversorEstiloWpf.ConverterCor(corHex) ?? Brushes.Transparent;
                var corStatus = temCategoria
                    ? new SolidColorBrush(Color.FromRgb(141, 230, 166))
                    : new SolidColorBrush(Color.FromRgb(148, 168, 194));

                return (
                    Elemento: e,
                    TemCategoria: temCategoria,
                    Categoria: vinculada,
                    CorHex: corHex,
                    Fonte: fonte,
                    Tamanho: tamanho,
                    Prioridade: prioridade,
                    Item: new ItemElementoRoslyn(e, nomeAmigavel, nomeTecnico, vinculada, corStatus, amostra)
                );
            })
            .Where(x => string.IsNullOrEmpty(filtro) ||
                        x.Item.NomeAmigavel.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                        x.Item.NomeTecnico.Contains(filtro, StringComparison.OrdinalIgnoreCase) ||
                        x.Item.CategoriaVinculada.Contains(filtro, StringComparison.OrdinalIgnoreCase));

        var ordenados = criterio switch
        {
            CriterioOrdenacaoListagem.Cor => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.CorHex) ? 1 : 0)
                .ThenBy(x => x.CorHex, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Fonte => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.Fonte) ? 1 : 0)
                .ThenBy(x => x.Fonte, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tamanho => projetados
                .OrderByDescending(x => x.Tamanho)
                .ThenBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tipo => projetados
                .OrderBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Prioridade => projetados
                .OrderByDescending(x => x.Prioridade)
                .ThenBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase),
            _ => projetados
                .OrderBy(x => x.TemCategoria ? 0 : 1)
                .ThenBy(x => x.Categoria, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Item.NomeAmigavel, StringComparer.OrdinalIgnoreCase)
        };

        var itens = ordenados.Select(x => x.Item).ToList();

        ListaElementosRoslyn.ItemsSource = itens;

        foreach (var item in itens.Where(i => selecionadosAnteriores.Contains(i.Elemento)))
            ListaElementosRoslyn.SelectedItems.Add(item);
    }

    private static string ObterNomeAmigavelElemento(ElementoSintaticoCSharp elemento) => elemento switch
    {
        ElementoSintaticoCSharp.PalavraChave => "Palavras-chave (public, static, class, new, using)",
        ElementoSintaticoCSharp.PalavraChaveControleFluxo => "Controle de fluxo (if, else, switch, for, return, await)",
        ElementoSintaticoCSharp.PalavraChaveContextual => "Contextuais (var, async, partial, record, where, select)",
        ElementoSintaticoCSharp.TipoPrimitivo => "Tipos primitivos (int, string, bool, double, void)",
        ElementoSintaticoCSharp.LiteralBooleanoOuNulo => "true / false / null / default",
        ElementoSintaticoCSharp.DeclaracaoNamespace => "namespace",
        ElementoSintaticoCSharp.DeclaracaoClasse => "Declaração de class",
        ElementoSintaticoCSharp.DeclaracaoInterface => "Declaração de interface",
        ElementoSintaticoCSharp.DeclaracaoStruct => "Declaração de struct",
        ElementoSintaticoCSharp.DeclaracaoRecord => "Declaração de record",
        ElementoSintaticoCSharp.DeclaracaoEnum => "Declaração de enum",
        ElementoSintaticoCSharp.DeclaracaoDelegate => "Declaração de delegate",
        ElementoSintaticoCSharp.ParametroTipoGenerico => "Generic (<T>, <TResult>)",
        ElementoSintaticoCSharp.ReferenciaTipo => "Referência de tipo (new Tipo, retorno, herança)",
        ElementoSintaticoCSharp.DeclaracaoMetodo => "Declaração de método / function",
        ElementoSintaticoCSharp.DeclaracaoConstrutor => "Construtor (ctor)",
        ElementoSintaticoCSharp.InvocacaoMetodo => "Chamada de método — Metodo()",
        ElementoSintaticoCSharp.DeclaracaoPropriedade => "Propriedade (get / set)",
        ElementoSintaticoCSharp.DeclaracaoCampo => "Campo / const de classe",
        ElementoSintaticoCSharp.DeclaracaoEvento => "event",
        ElementoSintaticoCSharp.DeclaracaoMembroEnum => "Item de enum",
        ElementoSintaticoCSharp.AcessoMembro => "Acesso a membro (objeto.Propriedade)",
        ElementoSintaticoCSharp.DeclaracaoParametro => "Parâmetro",
        ElementoSintaticoCSharp.DeclaracaoVariavelLocal => "Variável local",
        ElementoSintaticoCSharp.IdentificadorComum => "Identificador comum",
        ElementoSintaticoCSharp.Atributo => "Atributo ([Obsolete], [HttpGet])",
        ElementoSintaticoCSharp.DiretivaPreprocessador => "Diretiva (#if, #region, #nullable)",
        ElementoSintaticoCSharp.CodigoDesativadoPreprocessador => "Código desativado (#if falso)",
        ElementoSintaticoCSharp.StringLiteral => "string (\"...\", @\"...\", \"\"\"...\"\"\")",
        ElementoSintaticoCSharp.StringInterpolada => "string interpolada ($\"...\")",
        ElementoSintaticoCSharp.CaractereLiteral => "char ('a')",
        ElementoSintaticoCSharp.NumeroLiteral => "Números",
        ElementoSintaticoCSharp.ComentarioLinha => "Comentário de linha (//)",
        ElementoSintaticoCSharp.ComentarioBloco => "Comentário de bloco (/* ... */)",
        ElementoSintaticoCSharp.ComentarioDocumentacaoXml => "Comentário XML (///)",
        ElementoSintaticoCSharp.Operador => "Operadores (+, =, =>, ??, ==)",
        ElementoSintaticoCSharp.Pontuacao => "Pontuação ({ }, ( ), [ ], ; , .)",
        _ => elemento.ToString()
    };

    private void AtualizarListaRegrasManuais(string? idSelecionar = null)
    {
        var selecionadoAnterior = idSelecionar ?? (ListaRegrasManuais.SelectedItem as ItemRegraManual)?.Id;
        var criterio = ObterOrdenacaoSelecionada(ComboOrdenacaoAba3);

        var projetados = _perfil.RegrasManuais
            .Select(r =>
            {
                var estilo = _perfil.ObterEstiloEfetivo(r.CategoriaId);
                var corHex = estilo?.CorHex ?? string.Empty;
                var fonte = estilo?.FamiliaFonte ?? string.Empty;
                var tamanho = estilo?.TamanhoFonte ?? 0;
                var amostra = ConversorEstiloWpf.ConverterCor(corHex) ?? Brushes.Transparent;

                var detalheMargem = r.MargemCaracteresAntes > 0 || r.MargemCaracteresDepois > 0
                    ? $" · Margem -{r.MargemCaracteresAntes}/+{r.MargemCaracteresDepois}"
                    : string.Empty;
                var resumo = $"{r.CategoriaId.Valor} · {r.Regiao}{detalheMargem} · {(r.Ativa ? "Ativa" : "Inativa")}";

                return (
                    Regra: r,
                    CorHex: corHex,
                    Fonte: fonte,
                    Tamanho: tamanho,
                    Item: new ItemRegraManual(r.Id, resumo, amostra)
                );
            });

        var ordenados = criterio switch
        {
            CriterioOrdenacaoListagem.Cor => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.CorHex) ? 1 : 0)
                .ThenBy(x => x.CorHex, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Fonte => projetados
                .OrderBy(x => string.IsNullOrEmpty(x.Fonte) ? 1 : 0)
                .ThenBy(x => x.Fonte, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tamanho => projetados
                .OrderByDescending(x => x.Tamanho)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Tipo => projetados
                .OrderBy(x => x.Regra.Regiao.ToString(), StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase),
            CriterioOrdenacaoListagem.Prioridade => projetados
                .OrderByDescending(x => x.Regra.Prioridade)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase),
            _ => projetados
                .OrderBy(x => x.Regra.CategoriaId.Valor, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Regra.Id, StringComparer.OrdinalIgnoreCase)
        };

        var itens = ordenados.Select(x => x.Item).ToList();

        TextoContagemRegras.Text = $"Regras manuais ({itens.Count})";
        ListaRegrasManuais.ItemsSource = itens;

        if (selecionadoAnterior != null)
        {
            var correspondente = itens.FirstOrDefault(i =>
                string.Equals(i.Id, selecionadoAnterior, StringComparison.OrdinalIgnoreCase));
            if (correspondente != null)
                ListaRegrasManuais.SelectedItem = correspondente;
        }
    }

    private void AtualizarEditorTeste()
    {
        _integrador?.DefinirPerfil(_perfil);
        if (ReferenceEquals(_integrador?.Coordenador.UltimoResultado, ResultadoClassificacao.Vazio))
            LimparStatusAnalise();
    }

    private void LimparStatusAnalise()
    {
        TextoStatusAnalise.Text = "Aguardando classificação…";
        BotaoDiagnosticosRegras.Visibility = Visibility.Collapsed;
    }

    private void AoReceberClassificacaoTeste(object? sender, ResultadoClassificacao resultado)
    {
        var totalManuais = resultado.Trechos.Count(t => t.Origem == OrigemClassificacao.RegraManual);
        var totalAutomaticos = resultado.Trechos.Count - totalManuais;

        Dispatcher.BeginInvoke(() =>
        {
            if (_integrador?.Coordenador.EhResultadoAtual(resultado) != true)
                return;

            TextoStatusAnalise.Text = EditorTeste.Document.TextLength > OpcoesCoordenadorTipografia.Padrao.LimiteCaracteres
                ? "O texto excede o limite de classificação tipográfica."
                : $"Classificados: {resultado.Trechos.Count} trechos ({totalAutomaticos} automáticos · {totalManuais} manuais) · Regiões: {resultado.Regioes.Count}";
            var totalDiagnosticos = resultado.DiagnosticosRegras.Count;
            BotaoDiagnosticosRegras.Content = $"Diagnósticos ({totalDiagnosticos})";
            BotaoDiagnosticosRegras.Visibility = totalDiagnosticos > 0 ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    // --- Eventos da Barra Superior ---

    private void AoAlterarNomePerfil(object sender, TextChangedEventArgs e)
    {
        if (_carregandoCampos) return;
        var nome = CampoNomePerfil.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(nome))
            _perfil.AtualizarInformacoes(nome);
    }

    private void AoAlterarOpcaoRoslyn(object sender, RoutedEventArgs e)
    {
        if (_carregandoCampos) return;
        _perfil.AtualizarInformacoes(_perfil.Nome, usarAnaliseRoslyn: CaixaUsarRoslyn.IsChecked == true);
        AtualizarEditorTeste();
    }

    private void AoComecarDoZero(object sender, RoutedEventArgs e)
    {
        _perfil = FabricaPerfilTipografia.CriarDoZero("Perfil do Zero");
        AtualizarInterfaceCompleta();
        ExibirFeedback("Novo perfil vazio criado. Adicione suas categorias, mapeamentos Roslyn ou regras manuais.", ehErro: false);
    }

    private void AoCarregarRoslynCompleto(object sender, RoutedEventArgs e)
    {
        _perfil = FabricaPerfilTipografia.CriarPadraoRoslynCompleto();
        AtualizarInterfaceCompleta();
        ExibirFeedback("Carregado o padrão Roslyn completo (todas as categorias sintáticas granulares).", ehErro: false);
    }

    private void AoCarregarRoslynAgrupado(object sender, RoutedEventArgs e)
    {
        _perfil = FabricaPerfilTipografia.CriarPadraoRoslynAgrupado();
        AtualizarInterfaceCompleta();
        ExibirFeedback("Carregado o padrão Roslyn agrupado com as cores padrão do Visual Studio.", ehErro: false);
    }

    private void AoAplicarCoresPadraoVisualStudio(object sender, RoutedEventArgs e)
    {
        var total = TemaPadraoVisualStudioRoslyn.AplicarNoPerfil(_perfil);
        AtualizarInterfaceCompleta();
        ExibirFeedback($"Cores padrão do Visual Studio (C# / Roslyn) aplicadas em {total} categoria(s).", ehErro: false);
    }

    private async void AoSalvarPerfilJson(object sender, RoutedEventArgs e)
    {
        if (_carregandoPerfilPadrao)
        {
            ExibirFeedback("Aguarde o carregamento do perfil salvo antes de gravar.", ehErro: true);
            return;
        }
        if (_perfilPadraoIlegivel)
        {
            ExibirFeedback("O perfil salvo foi preservado. Exporte para outro arquivo ou corrija o perfil salvo e reabra a janela.", ehErro: true);
            return;
        }
        try
        {
            await _repositorio.SalvarAsync(_perfil, CaminhoPerfilPadrao);
            PerfilSalvo?.Invoke(this, _perfil);
            ExibirFeedback($"Perfil salvo com sucesso em: {CaminhoPerfilPadrao}", ehErro: false);
        }
        catch (Exception erro)
        {
            ExibirFeedback($"Erro ao salvar o perfil: {erro.Message}", ehErro: true);
        }
    }

    private async void AoImportarPerfilJson(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFileDialog
        {
            Title = "Importar perfil de tipografia (JSON)",
            Filter = "Arquivos JSON (*.json)|*.json|Todos os arquivos (*.*)|*.*"
        };

        if (dialogo.ShowDialog(this) != true)
            return;

        try
        {
            var importado = await _repositorio.CarregarAsync(dialogo.FileName);
            if (importado == null)
            {
                ExibirFeedback("O arquivo selecionado não contém um perfil válido.", ehErro: true);
                return;
            }

            _perfil = importado;
            AtualizarInterfaceCompleta();
            ExibirFeedback($"Perfil '{_perfil.Nome}' importado de {Path.GetFileName(dialogo.FileName)}.", ehErro: false);
        }
        catch (Exception erro)
        {
            ExibirFeedback($"Erro ao importar JSON: {erro.Message}", ehErro: true);
        }
    }

    private async void AoSobreporPerfilJson(object sender, RoutedEventArgs e)
    {
        if (_carregandoPerfilPadrao)
        {
            ExibirFeedback("Aguarde o carregamento do perfil salvo.", ehErro: true);
            return;
        }

        var dialogo = new OpenFileDialog
        {
            Title = "Selecionar o perfil com maior precedência",
            Filter = "Arquivos JSON (*.json)|*.json"
        };
        if (dialogo.ShowDialog(this) != true) return;

        BotaoSobreporPerfil.IsEnabled = false;
        try
        {
            if (!await SobreporPerfilJsonAsync(dialogo.FileName) && _integrador is not null)
                ExibirFeedback("O perfil aberto mudou durante a leitura. Selecione novamente o JSON.", ehErro: true);
        }
        catch (Exception erro)
        {
            if (_integrador is not null)
                ExibirFeedback($"Não foi possível sobrepor o perfil: {erro.Message}", ehErro: true);
        }
        finally
        {
            BotaoSobreporPerfil.IsEnabled = true;
        }
    }

    internal async Task<bool> SobreporPerfilJsonAsync(string caminho)
    {
        var perfilBase = _perfil;
        var camada = await _repositorio.CarregarAsync(caminho)
            ?? throw new IOException("O arquivo selecionado não está disponível.");
        if (_integrador is null || !ReferenceEquals(_perfil, perfilBase)) return false;

        _perfil = CompositorPerfisTipografia.Sobrepor(perfilBase, camada);
        AtualizarInterfaceCompleta();
        ExibirFeedback($"Perfil '{camada.Nome}' sobreposto ao perfil aberto.", ehErro: false);
        return true;
    }

    private void AoAbrirComposicoes(object sender, RoutedEventArgs e)
    {
        if (_carregandoPerfilPadrao)
        {
            ExibirFeedback("Aguarde o carregamento do perfil salvo.", ehErro: true);
            return;
        }

        var janela = new JanelaComposicaoTipografica { Owner = this };
        if (janela.ShowDialog() != true || janela.PerfilResultante is not { } perfil) return;
        _perfil = perfil;
        AtualizarInterfaceCompleta();
        ExibirFeedback("Perfil carregado a partir da composição vinculada.", ehErro: false);
    }

    private async void AoExportarPerfilJson(object sender, RoutedEventArgs e)
    {
        var dialogo = new SaveFileDialog
        {
            Title = "Exportar perfil de tipografia (JSON)",
            Filter = "Arquivos JSON (*.json)|*.json",
            FileName = "TipografiaPerfil.json",
            DefaultExt = ".json",
            AddExtension = true
        };

        if (dialogo.ShowDialog(this) != true)
            return;

        try
        {
            await _repositorio.SalvarAsync(_perfil, dialogo.FileName);
            ExibirFeedback($"Perfil exportado para: {dialogo.FileName}", ehErro: false);
        }
        catch (Exception erro)
        {
            ExibirFeedback($"Erro ao exportar JSON: {erro.Message}", ehErro: true);
        }
    }

    // --- Eventos da Aba 1: Categorias e Estilos ---

    private void AoSelecionarCategoria(object sender, SelectionChangedEventArgs e)
    {
        if (ListaCategorias.SelectedItem is not ItemListaCategoria item)
            return;

        var definicao = _perfil.ObterCategoria(item.Id);
        if (definicao == null)
            return;

        var estilo = _perfil.ObterEstiloEfetivo(definicao.Id) ?? EstiloTipografico.Vazio;

        _carregandoCampos = true;
        try
        {
            CampoCategoriaId.Text = definicao.Id.Valor;
            CampoCategoriaNome.Text = definicao.NomeExibicao;
            CampoCategoriaDescricao.Text = definicao.Descricao;
            ComboCategoriaGrupo.SelectedItem = definicao.Grupo;
            CampoCategoriaPrioridade.Text = definicao.Prioridade.ToString(CultureInfo.InvariantCulture);
            CaixaCategoriaAtiva.IsChecked = definicao.Ativa;

            ComboFamiliaFonte.Text = estilo.FamiliaFonte ?? OpcaoPadrao;
            ComboTamanhoFonte.Text = estilo.TamanhoFonte?.ToString(CultureInfo.InvariantCulture) ?? OpcaoPadrao;
            ComboPesoFonte.SelectedItem = estilo.PesoFonte ?? OpcaoPadrao;
            CampoCorHex.Text = estilo.CorHex ?? string.Empty;
            CampoCorFundoHex.Text = estilo.CorFundoHex ?? string.Empty;
            CaixaItalico.IsChecked = estilo.Italico;
            CaixaSublinhado.IsChecked = estilo.Sublinhado;
            CaixaTachado.IsChecked = estilo.Tachado;
            AtualizarAmostraCor(CampoCorHex.Text);
        }
        finally
        {
            _carregandoCampos = false;
        }
    }

    private void AoCriarNovaCategoria(object sender, RoutedEventArgs e)
    {
        ListaCategorias.SelectedItem = null;
        LimparFormularioCategoria();
        CampoCategoriaId.Focus();
        ExibirFeedback("Preencha os dados da nova categoria e clique em 'Aplicar categoria no perfil'.", ehErro: false);
    }

    private void AoAdicionarCategoriasDaLinguagem(object sender, RoutedEventArgs e)
    {
        if (_carregandoPerfilPadrao)
        {
            ExibirFeedback("Aguarde o carregamento do perfil salvo.", ehErro: true);
            return;
        }

        var linguagem = ComboLinguagemTeste.SelectedItem?.ToString() ?? "C#";
        var (categorias, mapeamentos) = FabricaPerfilTipografia.AdicionarCategoriasAusentes(
            _perfil, linguagem, CatalogoClassificadoresTipografia.SemRoslyn);
        if (categorias + mapeamentos == 0)
        {
            ExibirFeedback($"As categorias de {linguagem} já estão cadastradas neste perfil.", ehErro: false);
            return;
        }

        AtualizarInterfaceCompleta();
        var mensagem = $"Categorias adicionadas para {linguagem}: {categorias}.";
        if (mapeamentos > 0) mensagem += $" Mapeamentos novos: {mapeamentos}.";
        ExibirFeedback(mensagem, ehErro: false);
    }

    private void LimparFormularioCategoria()
    {
        _carregandoCampos = true;
        try
        {
            CampoCategoriaId.Text = string.Empty;
            CampoCategoriaNome.Text = string.Empty;
            CampoCategoriaDescricao.Text = string.Empty;
            ComboCategoriaGrupo.SelectedItem = GrupoCategoria.Personalizado;
            CampoCategoriaPrioridade.Text = "10";
            CaixaCategoriaAtiva.IsChecked = true;
            ComboFamiliaFonte.Text = OpcaoPadrao;
            ComboTamanhoFonte.Text = OpcaoPadrao;
            ComboPesoFonte.SelectedItem = OpcaoPadrao;
            CampoCorHex.Text = string.Empty;
            CampoCorFundoHex.Text = string.Empty;
            CaixaItalico.IsChecked = null;
            CaixaSublinhado.IsChecked = null;
            CaixaTachado.IsChecked = null;
            AtualizarAmostraCor(string.Empty);
        }
        finally
        {
            _carregandoCampos = false;
        }
    }

    private void AoAplicarCategoria(object sender, RoutedEventArgs e)
    {
        var id = CampoCategoriaId.Text?.Trim();
        var nome = CampoCategoriaNome.Text?.Trim();

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(nome))
        {
            ExibirFeedback("Informe o Identificador único e o Nome de exibição da categoria.", ehErro: true);
            return;
        }

        if (!int.TryParse(CampoCategoriaPrioridade.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prioridade))
            prioridade = 10;

        if (!TentarMontarEstiloDaAba1(out var estilo, out var erro))
        {
            ExibirFeedback(erro!, ehErro: true);
            return;
        }

        var grupo = ComboCategoriaGrupo.SelectedItem is GrupoCategoria g ? g : GrupoCategoria.Personalizado;
        var existente = _perfil.ObterCategoria(id);
        var origem = existente?.Origem ?? OrigemClassificacao.RoslynSintatico;

        var definicao = new DefinicaoCategoria(
            id,
            nome,
            grupo,
            estilo,
            CampoCategoriaDescricao.Text ?? string.Empty,
            prioridade,
            CaixaCategoriaAtiva.IsChecked == true,
            origem);

        _perfil.AdicionarOuAtualizarCategoria(definicao);
        _perfil.LimparEstiloPersonalizado(id);

        AtualizarListaCategorias(id);
        AtualizarCombosDeCategorias();
        AtualizarListaElementosRoslyn();
        AtualizarEditorTeste();
        ExibirFeedback($"Categoria '{nome}' ({id}) aplicada e atualizada no editor de teste.", ehErro: false);
    }

    private void AoLimparEstiloCategoria(object sender, RoutedEventArgs e)
    {
        ComboFamiliaFonte.Text = OpcaoPadrao;
        ComboTamanhoFonte.Text = OpcaoPadrao;
        ComboPesoFonte.SelectedItem = OpcaoPadrao;
        CampoCorHex.Text = string.Empty;
        CampoCorFundoHex.Text = string.Empty;
        CaixaItalico.IsChecked = null;
        CaixaSublinhado.IsChecked = null;
        CaixaTachado.IsChecked = null;
    }

    private void AoAplicarEstiloNasSelecionadas(object sender, RoutedEventArgs e)
    {
        var selecionadas = ListaCategorias.SelectedItems.OfType<ItemListaCategoria>().ToList();
        if (selecionadas.Count == 0)
        {
            ExibirFeedback("Selecione uma ou mais categorias na lista à esquerda (Ctrl/Shift).", ehErro: true);
            return;
        }

        if (!TentarMontarEstiloDaAba1(out var estilo, out var erro))
        {
            ExibirFeedback(erro!, ehErro: true);
            return;
        }

        foreach (var item in selecionadas)
        {
            var definicao = _perfil.ObterCategoria(item.Id);
            if (definicao == null) continue;

            definicao.DefinirEstiloPadrao(estilo!);
            _perfil.LimparEstiloPersonalizado(item.Id);
        }

        AtualizarListaCategorias(selecionadas[0].Id);
        AtualizarEditorTeste();
        ExibirFeedback($"Estilo aplicado em {selecionadas.Count} categoria(s) selecionada(s).", ehErro: false);
    }

    private void AoEnviarCategoriaParaRegrasManuais(object sender, RoutedEventArgs e)
    {
        var selecionadas = ListaCategorias.SelectedItems.OfType<ItemListaCategoria>().ToList();
        var categoriaId = selecionadas.FirstOrDefault()?.Id ?? CampoCategoriaId.Text?.Trim();

        if (string.IsNullOrWhiteSpace(categoriaId))
        {
            ExibirFeedback("Selecione uma categoria na lista à esquerda para enviar para Regras Manuais.", ehErro: true);
            return;
        }

        var definicao = _perfil.ObterCategoria(categoriaId);
        var nomeExibicao = !string.IsNullOrWhiteSpace(CampoCategoriaNome.Text)
            ? CampoCategoriaNome.Text.Trim()
            : definicao?.NomeExibicao ?? categoriaId;

        if (!TentarMontarEstiloDaAba1(out var estiloFormulario, out _))
            estiloFormulario = _perfil.ObterEstiloEfetivo(categoriaId) ?? EstiloTipografico.Vazio;

        if (!int.TryParse(CampoCategoriaPrioridade.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prioridade))
            prioridade = definicao?.Prioridade ?? 100;

        var ativa = CaixaCategoriaAtiva.IsChecked ?? definicao?.Ativa ?? true;

        var regraExistente = _perfil.RegrasManuais.FirstOrDefault(r => r.CategoriaId.Equals(categoriaId));
        var elementosMapeados = _perfil.MapeamentosRoslyn
            .Where(par => par.Value.Equals(categoriaId))
            .Select(par => par.Key)
            .ToList();

        var regiaoSugerida = regraExistente?.Regiao
            ?? (elementosMapeados.Count > 0
                ? DeterminarRegiaoParaElementos(elementosMapeados)
                : definicao?.Grupo switch
                {
                    GrupoCategoria.Comentarios => RegiaoCodigo.Comentario,
                    GrupoCategoria.Literais => RegiaoCodigo.TextoLiteral,
                    _ => RegiaoCodigo.Codigo
                });

        List<BlocoQuebraCabecaRegex> blocosSugeridos;
        string? regexDireta = null;

        if (elementosMapeados.Count > 0)
        {
            blocosSugeridos = ConstruirBlocosParaElementosRoslyn(elementosMapeados);
        }
        else if (regraExistente != null)
        {
            blocosSugeridos = [];
            regexDireta = regraExistente.PadraoRegex;
        }
        else
        {
            blocosSugeridos =
            [
                new BlocoQuebraCabecaRegex
                {
                    PecaId = "pad-identificador",
                    Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado,
                    NomeGrupoCaptura = "valor"
                }
            ];
        }

        EnviarReferenciaParaRegrasManuais(
            categoriaId: categoriaId,
            regraIdSugerido: regraExistente?.Id ?? $"regra-{categoriaId}",
            regiaoSugerida: regiaoSugerida,
            resumoReferencia: $"Referência recebida da Aba 1 (Categoria): {nomeExibicao} ({categoriaId})",
            blocosSugeridos: blocosSugeridos,
            estiloExplicito: estiloFormulario,
            prioridade: regraExistente?.Prioridade ?? prioridade,
            ativa: regraExistente?.Ativa ?? ativa,
            ignorarMaiusculas: regraExistente?.IgnorarMaiusculas ?? false,
            grupoCapturaExplicito: regraExistente?.GrupoCaptura,
            linguagensExplicito: regraExistente != null ? string.Join(", ", regraExistente.Linguagens) : null,
            margemAntes: regraExistente?.MargemCaracteresAntes ?? 0,
            margemDepois: regraExistente?.MargemCaracteresDepois ?? 0,
            regexDiretaSeSemBlocos: regexDireta);
    }

    private bool TentarMontarEstiloDaAba1(out EstiloTipografico? estilo, out string? erro)
    {
        estilo = null;
        erro = null;

        double? tamanho = null;
        var textoTamanho = ComboTamanhoFonte.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(textoTamanho) && textoTamanho != OpcaoPadrao)
        {
            if (!double.TryParse(textoTamanho, NumberStyles.Float, CultureInfo.InvariantCulture, out var valorTamanho)
                || !double.IsFinite(valorTamanho) || valorTamanho is < 6 or > 128)
            {
                erro = "Tamanho de fonte inválido. Informe um valor entre 6 e 128 ou deixe (Padrão).";
                return false;
            }
            tamanho = valorTamanho;
        }

        var corHex = CampoCorHex.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(corHex) && !Regex.IsMatch(corHex, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
        {
            erro = "Cor hexadecimal inválida. Use #RRGGBB ou #AARRGGBB (ou deixe vazio).";
            return false;
        }

        var corFundoHex = CampoCorFundoHex.Text?.Trim();
        if (!string.IsNullOrEmpty(corFundoHex) && !Regex.IsMatch(corFundoHex, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
        {
            erro = "Fundo hexadecimal inválido. Use #RRGGBB ou #AARRGGBB.";
            return false;
        }

        var familia = ComboFamiliaFonte.Text?.Trim();
        if (string.IsNullOrWhiteSpace(familia) || familia == OpcaoPadrao)
            familia = null;

        var peso = ComboPesoFonte.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(peso) || peso == OpcaoPadrao)
            peso = null;

        estilo = new EstiloTipografico(
            familiaFonte: familia,
            tamanhoFonte: tamanho,
            pesoFonte: peso,
            corHex: string.IsNullOrWhiteSpace(corHex) ? null : corHex,
            italico: CaixaItalico.IsChecked,
            sublinhado: CaixaSublinhado.IsChecked,
            corFundoHex: corFundoHex,
            tachado: CaixaTachado.IsChecked);

        return true;
    }

    private void AoRemoverCategoria(object sender, RoutedEventArgs e)
    {
        var selecionadas = ListaCategorias.SelectedItems.OfType<ItemListaCategoria>().ToList();
        if (selecionadas.Count == 0)
            return;

        var removidas = 0;
        foreach (var item in selecionadas)
        {
            if (_perfil.RemoverCategoria(item.Id))
                removidas++;
        }

        if (removidas > 0)
        {
            AtualizarInterfaceCompleta();
            ExibirFeedback($"{removidas} categoria(s) removida(s) do perfil.", ehErro: false);
        }
    }

    private void AoAlterarCorHex(object sender, TextChangedEventArgs e)
    {
        AtualizarAmostraCor(CampoCorHex.Text);
    }

    private void AtualizarAmostraCor(string? corHex)
    {
        var pincel = ConversorEstiloWpf.ConverterCor(corHex);
        AmostraCorAtual.Background = pincel ?? Brushes.Transparent;
        AmostraCorAtual.BorderBrush = string.IsNullOrWhiteSpace(corHex) || pincel != null
            ? new SolidColorBrush(Color.FromRgb(127, 152, 184))
            : Brushes.OrangeRed;
    }

    // --- Eventos da Aba 2: Mapeamento Roslyn ---

    private void AoFiltrarElementosRoslyn(object sender, TextChangedEventArgs e)
    {
        AtualizarListaElementosRoslyn();
    }

    private void AoSelecionarElementoRoslyn(object sender, SelectionChangedEventArgs e)
    {
        var selecionados = ListaElementosRoslyn.SelectedItems.OfType<ItemElementoRoslyn>().ToList();
        if (selecionados.Count == 0)
        {
            TextoElementoSelecionado.Text = "(selecione 1 ou vários itens à esquerda com Ctrl/Shift)";
            return;
        }

        TextoElementoSelecionado.Text = selecionados.Count == 1
            ? $"{selecionados[0].NomeAmigavel} ({selecionados[0].NomeTecnico})"
            : $"{selecionados.Count} selecionados: {string.Join(", ", selecionados.Take(4).Select(i => i.NomeAmigavel))}{(selecionados.Count > 4 ? "..." : "")}";

        var primeiro = selecionados[0];
        if (_perfil.MapeamentosRoslyn.TryGetValue(primeiro.Elemento, out var categoriaId) &&
            ComboCategoriaParaRoslyn.Items.Contains(categoriaId.Valor))
        {
            ComboCategoriaParaRoslyn.SelectedItem = categoriaId.Valor;
        }
        else
        {
            ComboCategoriaParaRoslyn.SelectedItem = OpcaoNenhum;
        }
    }

    private void AoVincularElementoRoslyn(object sender, RoutedEventArgs e)
    {
        var selecionados = ListaElementosRoslyn.SelectedItems.OfType<ItemElementoRoslyn>().ToList();
        if (selecionados.Count == 0)
        {
            ExibirFeedback("Selecione um ou mais elementos do Roslyn na lista à esquerda (Ctrl/Shift).", ehErro: true);
            return;
        }

        var destino = ComboCategoriaParaRoslyn.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(destino) || destino == OpcaoNenhum)
        {
            foreach (var item in selecionados)
                _perfil.RemoverMapeamentoRoslyn(item.Elemento);

            AtualizarListaElementosRoslyn();
            AtualizarEditorTeste();
            ExibirFeedback($"Mapeamento removido para {selecionados.Count} elemento(s).", ehErro: false);
            return;
        }

        foreach (var item in selecionados)
            _perfil.MapearElementoRoslyn(item.Elemento, destino);

        AtualizarListaElementosRoslyn();
        AtualizarEditorTeste();
        ExibirFeedback($"{selecionados.Count} elemento(s) vinculado(s) à categoria '{destino}'.", ehErro: false);
    }

    private void AoDesvincularElementoRoslyn(object sender, RoutedEventArgs e)
    {
        var selecionados = ListaElementosRoslyn.SelectedItems.OfType<ItemElementoRoslyn>().ToList();
        if (selecionados.Count == 0)
            return;

        foreach (var item in selecionados)
            _perfil.RemoverMapeamentoRoslyn(item.Elemento);

        ComboCategoriaParaRoslyn.SelectedItem = OpcaoNenhum;
        AtualizarListaElementosRoslyn();
        AtualizarEditorTeste();
        ExibirFeedback($"{selecionados.Count} elemento(s) desvinculado(s).", ehErro: false);
    }

    private void AoCriarCategoriaParaElementoRoslyn(object sender, RoutedEventArgs e)
    {
        var selecionados = ListaElementosRoslyn.SelectedItems.OfType<ItemElementoRoslyn>().ToList();
        if (selecionados.Count == 0)
        {
            ExibirFeedback("Selecione um ou mais elementos do Roslyn à esquerda para agrupar.", ehErro: true);
            return;
        }

        var nomePersonalizado = CampoNomeNovaCategoriaGrupo.Text?.Trim();
        var nomeExibicao = !string.IsNullOrWhiteSpace(nomePersonalizado)
            ? nomePersonalizado
            : selecionados.Count == 1
                ? selecionados[0].NomeAmigavel
                : $"Grupo ({selecionados[0].NomeTecnico} +{selecionados.Count - 1})";

        var baseId = !string.IsNullOrWhiteSpace(nomePersonalizado)
            ? nomePersonalizado
            : selecionados[0].NomeTecnico;

        var novoId = Regex.Replace(baseId, "([a-z])([A-Z])", "$1-$2").ToLowerInvariant();
        novoId = Regex.Replace(novoId, @"[^a-z0-9\-]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(novoId))
            novoId = "grupo-roslyn";

        if (!_perfil.PossuiCategoria(novoId))
        {
            _perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                novoId,
                nomeExibicao,
                GrupoCategoria.Personalizado,
                new EstiloTipografico(corHex: "#56CCF2"),
                $"Agrupamento de {selecionados.Count} elemento(s) Roslyn.",
                prioridade: 10,
                ativa: true,
                origem: OrigemClassificacao.RoslynSintatico));
        }

        foreach (var item in selecionados)
            _perfil.MapearElementoRoslyn(item.Elemento, novoId);

        CampoNomeNovaCategoriaGrupo.Text = string.Empty;
        AtualizarListaCategorias(novoId);
        AtualizarCombosDeCategorias();
        AtualizarListaElementosRoslyn();
        ComboCategoriaParaRoslyn.SelectedItem = novoId;
        AtualizarEditorTeste();
        ExibirFeedback($"Categoria '{nomeExibicao}' ({novoId}) criada agrupando {selecionados.Count} elemento(s).", ehErro: false);
    }

    private void AoEnviarRoslynParaRegrasManuais(object sender, RoutedEventArgs e)
    {
        var selecionados = ListaElementosRoslyn.SelectedItems.OfType<ItemElementoRoslyn>().ToList();
        if (selecionados.Count == 0)
        {
            ExibirFeedback("Selecione um ou mais elementos do Roslyn na lista à esquerda.", ehErro: true);
            return;
        }

        var elementos = selecionados.Select(s => s.Elemento).ToList();
        var primeiro = selecionados[0];

        var categoriaCombo = ComboCategoriaParaRoslyn.SelectedItem?.ToString();
        var categoriaVinculada =
            (_perfil.MapeamentosRoslyn.TryGetValue(primeiro.Elemento, out var catId) ? catId.Valor : null)
            ?? (!string.IsNullOrWhiteSpace(categoriaCombo) && categoriaCombo != OpcaoNenhum ? categoriaCombo : null)
            ?? Regex.Replace(primeiro.NomeTecnico, "([a-z])([A-Z])", "$1-$2").ToLowerInvariant();

        var definicao = _perfil.ObterCategoria(categoriaVinculada);
        var estilo = _perfil.ObterEstiloEfetivo(categoriaVinculada) ?? EstiloTipografico.Vazio;
        var regiaoSugerida = DeterminarRegiaoParaElementos(elementos);
        var blocosSugeridos = ConstruirBlocosParaElementosRoslyn(elementos);

        var nomes = string.Join(", ", selecionados.Take(3).Select(i => i.NomeAmigavel));
        if (selecionados.Count > 3)
            nomes += $" (+{selecionados.Count - 3})";

        EnviarReferenciaParaRegrasManuais(
            categoriaId: categoriaVinculada,
            regraIdSugerido: $"regra-{categoriaVinculada}",
            regiaoSugerida: regiaoSugerida,
            resumoReferencia: $"Referência recebida da Aba 2 (Roslyn): {nomes} → categoria '{categoriaVinculada}'",
            blocosSugeridos: blocosSugeridos,
            estiloExplicito: estilo,
            prioridade: definicao?.Prioridade ?? 100,
            ativa: definicao?.Ativa ?? true,
            ignorarMaiusculas: false);
    }

    private void EnviarReferenciaParaRegrasManuais(
        string categoriaId,
        string regraIdSugerido,
        RegiaoCodigo regiaoSugerida,
        string resumoReferencia,
        IReadOnlyList<BlocoQuebraCabecaRegex>? blocosSugeridos,
        EstiloTipografico? estiloExplicito = null,
        int prioridade = 100,
        bool ativa = true,
        bool ignorarMaiusculas = false,
        string? grupoCapturaExplicito = null,
        string? linguagensExplicito = null,
        int margemAntes = 0,
        int margemDepois = 0,
        string? regexDiretaSeSemBlocos = null)
    {
        ListaRegrasManuais.SelectedItem = null;
        CampoRegraId.Text = regraIdSugerido;
        ComboRegraCategoria.Text = categoriaId;
        if (ComboRegraCategoria.Items.Contains(categoriaId))
            ComboRegraCategoria.SelectedItem = categoriaId;

        ComboRegraRegiao.SelectedItem = regiaoSugerida;
        CampoRegraLinguagens.Text = string.IsNullOrWhiteSpace(linguagensExplicito) ? "CS, C#, .cs" : linguagensExplicito;
        SincronizarCaixasLinguagensDoTexto(CampoRegraLinguagens.Text);

        CampoRegraPrioridade.Text = prioridade.ToString(CultureInfo.InvariantCulture);
        CampoRegraMargemAntes.Text = Math.Max(0, margemAntes).ToString(CultureInfo.InvariantCulture);
        CampoRegraMargemDepois.Text = Math.Max(0, margemDepois).ToString(CultureInfo.InvariantCulture);
        CaixaRegraIgnorarMaiusculas.IsChecked = ignorarMaiusculas;
        CaixaRegraAtiva.IsChecked = ativa;
        CampoRegraGrupoCaptura.Text = grupoCapturaExplicito ?? string.Empty;

        AplicarEstiloNosCamposDaRegra(estiloExplicito ?? _perfil.ObterEstiloEfetivo(categoriaId) ?? EstiloTipografico.Vazio);

        _blocosQuebraCabeca.Clear();
        if (blocosSugeridos != null && blocosSugeridos.Count > 0)
        {
            _blocosQuebraCabeca.AddRange(blocosSugeridos);
            AtualizarListaQuebraCabeca(sincronizarRegex: true);
        }
        else
        {
            AtualizarListaQuebraCabeca(sincronizarRegex: false);
            CampoRegraRegex.Text = regexDiretaSeSemBlocos ?? string.Empty;
        }

        TextoReferenciaRecebida.Text = resumoReferencia;
        TextoReferenciaRecebida.Visibility = Visibility.Visible;

        AbasConfiguracao.SelectedIndex = 2;
        ExibirFeedback($"Referência e expressão enviadas para Regras Manuais ({categoriaId}).", ehErro: false);
    }

    private void AplicarEstiloNosCamposDaRegra(EstiloTipografico estilo)
    {
        ComboRegraFamiliaFonte.Text = estilo.FamiliaFonte ?? OpcaoPadrao;
        ComboRegraTamanhoFonte.Text = estilo.TamanhoFonte?.ToString(CultureInfo.InvariantCulture) ?? OpcaoPadrao;
        ComboRegraPesoFonte.SelectedItem = estilo.PesoFonte ?? OpcaoPadrao;
        CampoRegraCorHex.Text = estilo.CorHex ?? string.Empty;
        CampoRegraCorFundoHex.Text = estilo.CorFundoHex ?? string.Empty;
        CaixaRegraItalico.IsChecked = estilo.Italico;
        CaixaRegraSublinhado.IsChecked = estilo.Sublinhado;
        CaixaRegraTachado.IsChecked = estilo.Tachado;
        AtualizarAmostraCorNoControle(AmostraCorRegra, CampoRegraCorHex.Text);
    }

    private static RegiaoCodigo DeterminarRegiaoParaElementos(IReadOnlyList<ElementoSintaticoCSharp> elementos)
    {
        if (elementos.All(e => e is ElementoSintaticoCSharp.ComentarioLinha
                or ElementoSintaticoCSharp.ComentarioBloco
                or ElementoSintaticoCSharp.ComentarioDocumentacaoXml))
            return RegiaoCodigo.Comentario;

        if (elementos.All(e => e is ElementoSintaticoCSharp.StringLiteral
                or ElementoSintaticoCSharp.StringInterpolada
                or ElementoSintaticoCSharp.CaractereLiteral))
            return RegiaoCodigo.TextoLiteral;

        return RegiaoCodigo.Codigo;
    }

    private static List<BlocoQuebraCabecaRegex> ConstruirBlocosParaElementosRoslyn(IReadOnlyList<ElementoSintaticoCSharp> elementos)
    {
        if (elementos.Count == 0)
            return [];

        if (elementos.Count == 1)
            return SugerirBlocosParaElementoRoslyn(elementos[0]);

        // Combina todos os elementos selecionados usando o operador OU (|) no quebra-cabeça.
        var combinados = new List<BlocoQuebraCabecaRegex>();
        foreach (var elemento in elementos)
        {
            var blocosElemento = SugerirBlocosParaElementoRoslyn(elemento);
            if (blocosElemento.Count == 0)
                continue;

            var resultadoParcial = MontadorQuebraCabecaRegex.Montar(blocosElemento);
            if (string.IsNullOrWhiteSpace(resultadoParcial.PadraoGerado))
                continue;

            if (blocosElemento.Count == 1)
            {
                var unico = blocosElemento[0];
                combinados.Add(combinados.Count == 0
                    ? unico with { Operador = OperadorCombinacaoPeca.SeguidoDe }
                    : unico with { Operador = OperadorCombinacaoPeca.Ou });
            }
            else
            {
                for (var i = 0; i < blocosElemento.Count; i++)
                {
                    var bloco = blocosElemento[i];
                    if (i == 0 && combinados.Count > 0)
                        bloco = bloco with { Operador = OperadorCombinacaoPeca.Ou };
                    combinados.Add(bloco);
                }
            }
        }

        return combinados;
    }

    private static List<BlocoQuebraCabecaRegex> SugerirBlocosParaElementoRoslyn(ElementoSintaticoCSharp elemento) => elemento switch
    {
        // Palavras-chave
        ElementoSintaticoCSharp.PalavraChave =>
        [
            new BlocoQuebraCabecaRegex
            {
                PecaId = "lista-palavras",
                ParametroTexto = "public, private, protected, internal, static, readonly, const, class, interface, struct, record, enum, namespace, using, new, sealed, abstract, override, virtual"
            }
        ],
        ElementoSintaticoCSharp.PalavraChaveControleFluxo =>
        [
            new BlocoQuebraCabecaRegex
            {
                PecaId = "lista-palavras",
                ParametroTexto = "if, else, switch, case, for, foreach, while, do, break, continue, return, yield, try, catch, finally, throw, await"
            }
        ],
        ElementoSintaticoCSharp.PalavraChaveContextual =>
        [
            new BlocoQuebraCabecaRegex
            {
                PecaId = "lista-palavras",
                ParametroTexto = "var, async, partial, record, init, get, set, where, select, from, nameof, with, required"
            }
        ],
        ElementoSintaticoCSharp.TipoPrimitivo =>
        [
            new BlocoQuebraCabecaRegex
            {
                PecaId = "lista-palavras",
                ParametroTexto = "int, string, bool, double, decimal, float, long, short, byte, char, object, void"
            }
        ],
        ElementoSintaticoCSharp.LiteralBooleanoOuNulo =>
        [
            new BlocoQuebraCabecaRegex
            {
                PecaId = "lista-palavras",
                ParametroTexto = "true, false, null, default"
            }
        ],

        // Declarações de tipos e namespace
        ElementoSintaticoCSharp.DeclaracaoNamespace =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "namespace" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoClasse =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "class" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoInterface =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "interface" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoStruct =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "struct" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoRecord =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "record" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoEnum =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "enum" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador", Envoltorio = TipoEnvoltorioRegex.GrupoCapturaNomeado, NomeGrupoCaptura = "nome" }
        ],
        ElementoSintaticoCSharp.DeclaracaoDelegate =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "delegate" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" }
        ],
        ElementoSintaticoCSharp.ParametroTipoGenerico =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "sim-menor-que", Envoltorio = TipoEnvoltorioRegex.ExigirAtras },
            new BlocoQuebraCabecaRegex { PecaId = "car-letra-maiuscula-ascii" },
            new BlocoQuebraCabecaRegex { PecaId = "car-identificador-ascii", Quantificador = TipoQuantificadorRegex.ZeroOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "sim-maior-que", Envoltorio = TipoEnvoltorioRegex.ExigirAFrente }
        ],
        ElementoSintaticoCSharp.ReferenciaTipo =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pos-limite-palavra" },
            new BlocoQuebraCabecaRegex { PecaId = "car-letra-maiuscula-ascii" },
            new BlocoQuebraCabecaRegex { PecaId = "car-identificador-ascii", Quantificador = TipoQuantificadorRegex.ZeroOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pos-limite-palavra" }
        ],

        // Membros, métodos e variáveis
        ElementoSintaticoCSharp.DeclaracaoMetodo or ElementoSintaticoCSharp.DeclaracaoConstrutor or ElementoSintaticoCSharp.InvocacaoMetodo =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" },
            new BlocoQuebraCabecaRegex { PecaId = "del-abre-parenteses", Envoltorio = TipoEnvoltorioRegex.ExigirAFrente }
        ],
        ElementoSintaticoCSharp.DeclaracaoPropriedade or ElementoSintaticoCSharp.AcessoMembro =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pto-ponto-final", Envoltorio = TipoEnvoltorioRegex.ExigirAtras },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" }
        ],
        ElementoSintaticoCSharp.DeclaracaoCampo =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "sim-sublinhado" },
            new BlocoQuebraCabecaRegex { PecaId = "car-identificador-ascii", Quantificador = TipoQuantificadorRegex.UmOuMais }
        ],
        ElementoSintaticoCSharp.DeclaracaoEvento =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "lista-palavras", ParametroTexto = "event" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.UmOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" }
        ],
        ElementoSintaticoCSharp.DeclaracaoMembroEnum or ElementoSintaticoCSharp.DeclaracaoParametro or ElementoSintaticoCSharp.DeclaracaoVariavelLocal or ElementoSintaticoCSharp.IdentificadorComum =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" }
        ],

        // Atributos e diretivas
        ElementoSintaticoCSharp.Atributo =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "del-abre-colchetes" },
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" },
            new BlocoQuebraCabecaRegex { PecaId = "exceto-caracteres", ParametroTexto = "]\r\n", Quantificador = TipoQuantificadorRegex.ZeroOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "del-fecha-colchetes" }
        ],
        ElementoSintaticoCSharp.DiretivaPreprocessador or ElementoSintaticoCSharp.CodigoDesativadoPreprocessador =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pos-inicio-linha" },
            new BlocoQuebraCabecaRegex { PecaId = "esp-horizontal", Quantificador = TipoQuantificadorRegex.ZeroOuMais },
            new BlocoQuebraCabecaRegex { PecaId = "sim-hashtag" },
            new BlocoQuebraCabecaRegex { PecaId = "pad-resto-linha-nao-vazio" }
        ],

        // Literais
        ElementoSintaticoCSharp.StringLiteral =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-string-duplas" }
        ],
        ElementoSintaticoCSharp.StringInterpolada =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "sim-cifrao" },
            new BlocoQuebraCabecaRegex { PecaId = "pad-string-duplas" }
        ],
        ElementoSintaticoCSharp.CaractereLiteral =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-string-simples" }
        ],
        ElementoSintaticoCSharp.NumeroLiteral =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-numero-decimal" }
        ],

        // Comentários
        ElementoSintaticoCSharp.ComentarioLinha =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "op-coment-linha" },
            new BlocoQuebraCabecaRegex { PecaId = "pad-resto-linha" }
        ],
        ElementoSintaticoCSharp.ComentarioBloco =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "op-coment-bloco-abre" },
            new BlocoQuebraCabecaRegex { PecaId = "car-qualquer-com-quebras", Quantificador = TipoQuantificadorRegex.ZeroOuMais, Guloso = false },
            new BlocoQuebraCabecaRegex { PecaId = "op-coment-bloco-fecha" }
        ],
        ElementoSintaticoCSharp.ComentarioDocumentacaoXml =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "texto-literal", ParametroTexto = "///" },
            new BlocoQuebraCabecaRegex { PecaId = "pad-resto-linha" }
        ],

        // Operadores e pontuação
        ElementoSintaticoCSharp.Operador =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "classe-caracteres", ParametroTexto = "=+*/%!?&|<>-", Quantificador = TipoQuantificadorRegex.UmOuMais }
        ],
        ElementoSintaticoCSharp.Pontuacao =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "classe-caracteres", ParametroTexto = "{}()[];,." }
        ],

        _ =>
        [
            new BlocoQuebraCabecaRegex { PecaId = "pad-identificador" }
        ]
    };

    // --- Eventos da Aba 3: Regras Manuais ---

    private void AoSelecionarRegraManual(object sender, SelectionChangedEventArgs e)
    {
        if (ListaRegrasManuais.SelectedItem is not ItemRegraManual item)
            return;

        var regra = _perfil.RegrasManuais.FirstOrDefault(r =>
            string.Equals(r.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        if (regra == null)
            return;

        CampoRegraId.Text = regra.Id;
        ComboRegraCategoria.SelectedItem = regra.CategoriaId.Valor;
        ComboRegraCategoria.Text = regra.CategoriaId.Valor;
        CampoRegraRegex.Text = regra.PadraoRegex;
        ComboRegraRegiao.SelectedItem = regra.Regiao;
        CampoRegraLinguagens.Text = string.Join(", ", regra.Linguagens);
        SincronizarCaixasLinguagensDoTexto(CampoRegraLinguagens.Text);
        TextoReferenciaRecebida.Visibility = Visibility.Collapsed;
        CampoRegraGrupoCaptura.Text = regra.GrupoCaptura ?? string.Empty;
        CampoRegraPrioridade.Text = regra.Prioridade.ToString(CultureInfo.InvariantCulture);
        CampoRegraMargemAntes.Text = regra.MargemCaracteresAntes.ToString(CultureInfo.InvariantCulture);
        CampoRegraMargemDepois.Text = regra.MargemCaracteresDepois.ToString(CultureInfo.InvariantCulture);
        CaixaRegraIgnorarMaiusculas.IsChecked = regra.IgnorarMaiusculas;
        CaixaRegraAtiva.IsChecked = regra.Ativa;
        CarregarEstiloDaRegra(regra.CategoriaId.Valor);
    }

    private void AoAlterarCategoriaDaRegra(object sender, SelectionChangedEventArgs e)
    {
        var categoriaId = ComboRegraCategoria.SelectedItem?.ToString();
        if (!string.IsNullOrWhiteSpace(categoriaId))
            CarregarEstiloDaRegra(categoriaId);
    }

    private void AoAlterarCorHexRegra(object sender, TextChangedEventArgs e)
    {
        AtualizarAmostraCorNoControle(AmostraCorRegra, CampoRegraCorHex.Text);
    }

    private void CarregarEstiloDaRegra(string? categoriaId)
    {
        var estilo = !string.IsNullOrWhiteSpace(categoriaId)
            ? (_perfil.ObterEstiloEfetivo(categoriaId) ?? EstiloTipografico.Vazio)
            : EstiloTipografico.Vazio;

        AplicarEstiloNosCamposDaRegra(estilo);
    }

    private static void AtualizarAmostraCorNoControle(Border amostra, string? corHex)
    {
        var pincel = ConversorEstiloWpf.ConverterCor(corHex);
        amostra.Background = pincel ?? Brushes.Transparent;
        amostra.BorderBrush = string.IsNullOrWhiteSpace(corHex) || pincel != null
            ? new SolidColorBrush(Color.FromRgb(127, 152, 184))
            : Brushes.OrangeRed;
    }

    private void AoCriarNovaRegraManual(object sender, RoutedEventArgs e)
    {
        ListaRegrasManuais.SelectedItem = null;
        _blocosQuebraCabeca.Clear();
        AtualizarListaQuebraCabeca(sincronizarRegex: false);
        CampoRegraId.Text = string.Empty;
        CampoRegraRegex.Text = string.Empty;
        ComboRegraRegiao.SelectedItem = RegiaoCodigo.Comentario;
        CampoRegraLinguagens.Text = "CS, C#, .cs";
        SincronizarCaixasLinguagensDoTexto(CampoRegraLinguagens.Text);
        TextoReferenciaRecebida.Visibility = Visibility.Collapsed;
        CampoRegraGrupoCaptura.Text = string.Empty;
        CampoRegraPrioridade.Text = "100";
        CampoRegraMargemAntes.Text = "0";
        CampoRegraMargemDepois.Text = "0";
        CaixaRegraIgnorarMaiusculas.IsChecked = true;
        CaixaRegraAtiva.IsChecked = true;
        CarregarEstiloDaRegra(ComboRegraCategoria.Text);
        CampoRegraId.Focus();
    }

    // --- Montador Visual de Quebra-Cabeça (Select de Peças) ---

    private void AoAlterarGrupoPeca(object sender, SelectionChangedEventArgs e)
    {
        AtualizarPecasDisponiveisNoSelect();
    }

    private void AtualizarPecasDisponiveisNoSelect()
    {
        if (ComboPecaRegex == null)
            return;

        var grupo = (ComboGrupoPeca.SelectedItem as OpcaoGrupoPeca)?.Grupo;
        var pecas = CatalogoPecasRegex.ObterPorGrupo(grupo);

        ComboPecaRegex.ItemsSource = pecas;
        if (pecas.Count > 0)
            ComboPecaRegex.SelectedIndex = 0;
    }

    private void AoAlterarPecaSelecionada(object sender, SelectionChangedEventArgs e)
    {
        if (ComboPecaRegex.SelectedItem is not DefinicaoPecaRegex peca)
        {
            TextoDescricaoPeca.Text = string.Empty;
            PainelParametroPeca.Visibility = Visibility.Collapsed;
            return;
        }

        TextoDescricaoPeca.Text = peca.Descricao;
        PainelParametroPeca.Visibility = peca.PrecisaParametro ? Visibility.Visible : Visibility.Collapsed;

        if (peca.PrecisaParametro)
        {
            RotuloParametroPeca.Text = string.IsNullOrWhiteSpace(peca.ExemploParametro)
                ? peca.RotuloParametro
                : $"{peca.RotuloParametro} ({peca.ExemploParametro})";
            CampoParametroPeca.Text = string.Empty;
        }
    }

    private void AoAlterarQuantificadorPeca(object sender, SelectionChangedEventArgs e)
    {
        if (ComboQuantificadorPeca.SelectedItem is not OpcaoEnum<TipoQuantificadorRegex> opcao)
            return;

        var tipo = opcao.Valor;
        CampoQtdMin.IsEnabled = tipo is TipoQuantificadorRegex.Exatamente
            or TipoQuantificadorRegex.Entre
            or TipoQuantificadorRegex.NoMinimo;
        CampoQtdMax.IsEnabled = tipo is TipoQuantificadorRegex.Entre
            or TipoQuantificadorRegex.NoMaximo;
        CaixaPecaPreguicosa.IsEnabled = tipo is not TipoQuantificadorRegex.UmaVez
            and not TipoQuantificadorRegex.Exatamente;
        if (!CaixaPecaPreguicosa.IsEnabled)
            CaixaPecaPreguicosa.IsChecked = false;
    }

    private void AoAlterarEnvoltorioPeca(object sender, SelectionChangedEventArgs e)
    {
        var ehNomeado = ComboEnvoltorioPeca.SelectedItem is OpcaoEnum<TipoEnvoltorioRegex>
        {
            Valor: TipoEnvoltorioRegex.GrupoCapturaNomeado
        };
        PainelNomeCapturaPeca.Visibility = ehNomeado ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AoEncaixarPecaQuebraCabeca(object sender, RoutedEventArgs e)
    {
        if (ComboPecaRegex.SelectedItem is not DefinicaoPecaRegex peca)
        {
            ExibirFeedback("Escolha uma peça no select antes de encaixar.", ehErro: true);
            return;
        }

        var operador = (ComboOperadorPeca.SelectedItem as OpcaoEnum<OperadorCombinacaoPeca>)?.Valor
            ?? OperadorCombinacaoPeca.SeguidoDe;
        var quantificador = (ComboQuantificadorPeca.SelectedItem as OpcaoEnum<TipoQuantificadorRegex>)?.Valor
            ?? TipoQuantificadorRegex.UmaVez;
        var envoltorio = (ComboEnvoltorioPeca.SelectedItem as OpcaoEnum<TipoEnvoltorioRegex>)?.Valor
            ?? TipoEnvoltorioRegex.Nenhum;

        if (!int.TryParse(CampoQtdMin.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qtdMin) || qtdMin < 0)
            qtdMin = 1;
        if (!int.TryParse(CampoQtdMax.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qtdMax) || qtdMax < 0)
            qtdMax = Math.Max(qtdMin, 2);

        var bloco = new BlocoQuebraCabecaRegex
        {
            PecaId = peca.Id,
            Operador = operador,
            ParametroTexto = peca.PrecisaParametro ? CampoParametroPeca.Text : null,
            Quantificador = quantificador,
            QuantidadeMinima = qtdMin,
            QuantidadeMaxima = qtdMax,
            Guloso = CaixaPecaPreguicosa.IsChecked != true,
            Envoltorio = envoltorio,
            NomeGrupoCaptura = envoltorio == TipoEnvoltorioRegex.GrupoCapturaNomeado
                ? CampoNomeCapturaPeca.Text?.Trim()
                : null
        };

        try
        {
            _ = bloco.Compilar(peca);
        }
        catch (Exception erro)
        {
            ExibirFeedback($"Não foi possível encaixar a peça: {erro.Message}", ehErro: true);
            return;
        }

        _blocosQuebraCabeca.Add(bloco);
        AtualizarListaQuebraCabeca(sincronizarRegex: true);
        ListaBlocosQuebraCabeca.SelectedIndex = _blocosQuebraCabeca.Count - 1;
        ExibirFeedback($"Peça '{peca.NomeExibicao}' encaixada no quebra-cabeça.", ehErro: false);
    }

    private void AoSubirBlocoQuebraCabeca(object sender, RoutedEventArgs e)
    {
        var indice = ListaBlocosQuebraCabeca.SelectedIndex;
        if (indice <= 0 || indice >= _blocosQuebraCabeca.Count)
            return;

        (_blocosQuebraCabeca[indice - 1], _blocosQuebraCabeca[indice]) =
            (_blocosQuebraCabeca[indice], _blocosQuebraCabeca[indice - 1]);

        AtualizarListaQuebraCabeca(sincronizarRegex: true);
        ListaBlocosQuebraCabeca.SelectedIndex = indice - 1;
    }

    private void AoDescerBlocoQuebraCabeca(object sender, RoutedEventArgs e)
    {
        var indice = ListaBlocosQuebraCabeca.SelectedIndex;
        if (indice < 0 || indice >= _blocosQuebraCabeca.Count - 1)
            return;

        (_blocosQuebraCabeca[indice + 1], _blocosQuebraCabeca[indice]) =
            (_blocosQuebraCabeca[indice], _blocosQuebraCabeca[indice + 1]);

        AtualizarListaQuebraCabeca(sincronizarRegex: true);
        ListaBlocosQuebraCabeca.SelectedIndex = indice + 1;
    }

    private void AoRemoverBlocoQuebraCabeca(object sender, RoutedEventArgs e)
    {
        var indice = ListaBlocosQuebraCabeca.SelectedIndex;
        if (indice < 0 || indice >= _blocosQuebraCabeca.Count)
            return;

        _blocosQuebraCabeca.RemoveAt(indice);
        AtualizarListaQuebraCabeca(sincronizarRegex: true);
        if (_blocosQuebraCabeca.Count > 0)
            ListaBlocosQuebraCabeca.SelectedIndex = Math.Min(indice, _blocosQuebraCabeca.Count - 1);
    }

    private void AoLimparQuebraCabeca(object sender, RoutedEventArgs e)
    {
        _blocosQuebraCabeca.Clear();
        AtualizarListaQuebraCabeca(sincronizarRegex: true);
        ExibirFeedback("Quebra-cabeça limpo.", ehErro: false);
    }

    private void AtualizarListaQuebraCabeca(bool sincronizarRegex)
    {
        var itens = new List<ItemBlocoQuebraCabeca>(_blocosQuebraCabeca.Count);
        for (var i = 0; i < _blocosQuebraCabeca.Count; i++)
        {
            var bloco = _blocosQuebraCabeca[i];
            var definicao = CatalogoPecasRegex.ObterPorId(bloco.PecaId);
            if (definicao == null)
                continue;

            var fragmento = bloco.Compilar(definicao).Padrao;
            itens.Add(new ItemBlocoQuebraCabeca(bloco.Descrever(i, definicao), fragmento));
        }

        ListaBlocosQuebraCabeca.ItemsSource = itens;

        if (!sincronizarRegex)
            return;

        var resultado = MontadorQuebraCabecaRegex.Montar(_blocosQuebraCabeca);
        CampoRegraRegex.Text = resultado.PadraoGerado;

        if (resultado.GruposCapturaNomeados.Count > 0 && string.IsNullOrWhiteSpace(CampoRegraGrupoCaptura.Text))
            CampoRegraGrupoCaptura.Text = resultado.GruposCapturaNomeados[0];
    }

    private void AoAplicarRegraManual(object sender, RoutedEventArgs e)
    {
        var id = CampoRegraId.Text?.Trim();
        var categoriaId = ComboRegraCategoria.Text?.Trim();
        var padrao = CampoRegraRegex.Text;

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(categoriaId) || string.IsNullOrWhiteSpace(padrao))
        {
            ExibirFeedback("Informe o ID da regra, a Categoria alvo e a Expressão (via quebra-cabeça ou texto).", ehErro: true);
            return;
        }

        try
        {
            _ = new Regex(padrao, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException erroRegex)
        {
            ExibirFeedback($"Expressão regular inválida: {erroRegex.Message}", ehErro: true);
            return;
        }

        double? tamanho = null;
        var textoTamanho = ComboRegraTamanhoFonte.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(textoTamanho) && textoTamanho != OpcaoPadrao)
        {
            if (!double.TryParse(textoTamanho, NumberStyles.Float, CultureInfo.InvariantCulture, out var valorTamanho)
                || !double.IsFinite(valorTamanho) || valorTamanho is < 6 or > 128)
            {
                ExibirFeedback("Tamanho de fonte inválido na regra. Informe entre 6 e 128 ou (Padrão).", ehErro: true);
                return;
            }
            tamanho = valorTamanho;
        }

        var corHex = CampoRegraCorHex.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(corHex) && !Regex.IsMatch(corHex, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
        {
            ExibirFeedback("Cor hexadecimal inválida na regra. Use #RRGGBB ou #AARRGGBB (ou deixe vazio).", ehErro: true);
            return;
        }

        var corFundoHex = CampoRegraCorFundoHex.Text?.Trim();
        if (!string.IsNullOrEmpty(corFundoHex) && !Regex.IsMatch(corFundoHex, @"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
        {
            ExibirFeedback("Fundo hexadecimal inválido na regra. Use #RRGGBB ou #AARRGGBB.", ehErro: true);
            return;
        }

        var familia = ComboRegraFamiliaFonte.Text?.Trim();
        if (string.IsNullOrWhiteSpace(familia) || familia == OpcaoPadrao)
            familia = null;

        var peso = ComboRegraPesoFonte.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(peso) || peso == OpcaoPadrao)
            peso = null;

        var estiloRegra = new EstiloTipografico(
            familiaFonte: familia,
            tamanhoFonte: tamanho,
            pesoFonte: peso,
            corHex: string.IsNullOrWhiteSpace(corHex) ? null : corHex,
            italico: CaixaRegraItalico.IsChecked,
            sublinhado: CaixaRegraSublinhado.IsChecked,
            corFundoHex: corFundoHex,
            tachado: CaixaRegraTachado.IsChecked);

        if (!int.TryParse(CampoRegraPrioridade.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prioridade))
            prioridade = 100;

        if (!int.TryParse(CampoRegraMargemAntes.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var margemAntes) || margemAntes < 0)
        {
            ExibirFeedback("Margem antes inválida. Informe um número inteiro maior ou igual a 0.", ehErro: true);
            return;
        }

        if (!int.TryParse(CampoRegraMargemDepois.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var margemDepois) || margemDepois < 0)
        {
            ExibirFeedback("Margem depois inválida. Informe um número inteiro maior ou igual a 0.", ehErro: true);
            return;
        }

        var categoriaExistente = _perfil.ObterCategoria(categoriaId);
        if (categoriaExistente == null)
        {
            _perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                categoriaId,
                categoriaId,
                GrupoCategoria.RegraManual,
                estiloRegra,
                $"Categoria criada diretamente na regra manual '{id}'.",
                prioridade,
                ativa: true,
                origem: OrigemClassificacao.RegraManual));
        }
        else
        {
            categoriaExistente.DefinirEstiloPadrao(estiloRegra);
            _perfil.LimparEstiloPersonalizado(categoriaId);
        }

        var linguagens = (CampoRegraLinguagens.Text ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var regiao = ComboRegraRegiao.SelectedItem is RegiaoCodigo r ? r : RegiaoCodigo.Qualquer;

        var regra = new RegraManualTipografia(
            id: id,
            categoriaId: categoriaId,
            padraoRegex: padrao,
            linguagens: linguagens,
            regiao: regiao,
            grupoCaptura: CampoRegraGrupoCaptura.Text,
            prioridade: prioridade,
            ignorarMaiusculas: CaixaRegraIgnorarMaiusculas.IsChecked == true,
            ativa: CaixaRegraAtiva.IsChecked == true,
            margemCaracteresAntes: margemAntes,
            margemCaracteresDepois: margemDepois);

        _perfil.AdicionarOuAtualizarRegraManual(regra);
        AtualizarListaCategorias(categoriaId);
        AtualizarCombosDeCategorias();
        ComboRegraCategoria.Text = categoriaId;
        AtualizarListaRegrasManuais(id);
        AtualizarEditorTeste();
        ExibirFeedback($"Regra manual '{id}' e estilo da categoria '{categoriaId}' aplicados ao vivo no editor.", ehErro: false);
    }

    private void AoRemoverRegraManual(object sender, RoutedEventArgs e)
    {
        if (ListaRegrasManuais.SelectedItem is not ItemRegraManual item)
            return;

        if (_perfil.RemoverRegraManual(item.Id))
        {
            AtualizarListaRegrasManuais();
            AtualizarEditorTeste();
            ExibirFeedback($"Regra manual '{item.Id}' removida.", ehErro: false);
        }
    }

    // --- Eventos do Editor de Teste ---

    internal InspecaoEstiloTipografico? InspecionarEstiloTeste(out string mensagem)
    {
        var documento = EditorTeste.Document;
        var offset = EditorTeste.SelectionLength > 0 ? EditorTeste.SelectionStart : EditorTeste.CaretOffset;
        var linha = documento.GetLineByOffset(offset);
        if (linha.Length == 0)
        {
            mensagem = "Posicione o cursor em uma linha com texto.";
            return null;
        }

        if (documento.TextLength > OpcoesCoordenadorTipografia.Padrao.LimiteCaracteres)
        {
            mensagem = "O texto excede o limite de classificação tipográfica.";
            return null;
        }

        var coordenador = _integrador?.Coordenador;
        var resultado = coordenador?.UltimoResultado;
        if (coordenador is null || resultado is null || ReferenceEquals(resultado, ResultadoClassificacao.Vazio))
        {
            mensagem = "Aguarde a classificação do texto para inspecionar o estilo.";
            return null;
        }

        offset = Math.Min(offset, linha.EndOffset - 1);
        mensagem = $"Linha {linha.LineNumber} · coluna {offset - linha.Offset + 1}";
        return InspecaoEstiloTipografico.Gerar(coordenador.PerfilAtual, resultado, offset);
    }

    private void AoInspecionarEstiloTeste(object sender, RoutedEventArgs e)
    {
        var inspecao = InspecionarEstiloTeste(out var posicao);
        if (inspecao is null)
        {
            ExibirFeedback(posicao, ehErro: false);
            return;
        }

        var linhas = inspecao.Propriedades.Select(propriedade =>
            $"{propriedade.Nome,-15} {FormatarValorInspecionado(propriedade.Valor),-18} {DescreverFonte(propriedade.Fonte)}");
        var contribuicoes = inspecao.Contribuicoes.Select(DescreverFonte);
        var texto = string.Join(Environment.NewLine, linhas);
        if (inspecao.Contribuicoes.Count > 0)
            texto += Environment.NewLine + Environment.NewLine + "Contribuições da menor para a maior precedência"
                + Environment.NewLine + string.Join(Environment.NewLine, contribuicoes);

        MostrarRelatorioTeste($"Estilo do perfil · {posicao}", texto);
    }

    internal string[] ObterDiagnosticosRegrasTeste()
    {
        var diagnosticos = _integrador?.Coordenador.UltimoResultado.DiagnosticosRegras;
        return diagnosticos?.Select(item => $"{item.RegraId} · {DescreverDiagnostico(item.Motivo)}").ToArray() ?? [];
    }

    private void AoMostrarDiagnosticosRegras(object sender, RoutedEventArgs e)
    {
        var diagnosticos = ObterDiagnosticosRegrasTeste();
        if (diagnosticos.Length > 0)
            MostrarRelatorioTeste("Diagnósticos das regras manuais", string.Join(Environment.NewLine, diagnosticos));
    }

    private static string DescreverDiagnostico(MotivoDiagnosticoRegra motivo) => motivo switch
    {
        MotivoDiagnosticoRegra.RegioesIndisponiveis => "A análise atual não fornece as regiões exigidas por esta regra.",
        MotivoDiagnosticoRegra.ExpressaoInvalida => "A expressão regular é inválida.",
        MotivoDiagnosticoRegra.GrupoCapturaInexistente => "O grupo de captura configurado não existe na expressão.",
        MotivoDiagnosticoRegra.TempoLimiteDaRegra => "A regra excedeu seu tempo limite. Seus trechos foram descartados.",
        MotivoDiagnosticoRegra.OrcamentoDaAnalise => "A análise parou nesta regra por atingir o limite de tempo.",
        MotivoDiagnosticoRegra.LimiteDeTrechos => "A análise parou nesta regra por atingir o limite de trechos.",
        _ => motivo.ToString()
    };

    private void MostrarRelatorioTeste(string titulo, string texto)
    {
        new Window
        {
            Owner = this, Title = titulo, ShowInTaskbar = false,
            Width = 720, Height = 440, MinWidth = 420, MinHeight = 260, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox
            {
                Text = texto, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(14, 23, 38)), Foreground = Brushes.White,
                FontFamily = new FontFamily("Consolas"), Padding = new Thickness(12)
            }
        }.ShowDialog();
    }

    private static string FormatarValorInspecionado(object? valor) => valor switch
    {
        null => "Padrão do editor",
        true => "Sim",
        false => "Não",
        _ => Convert.ToString(valor, CultureInfo.CurrentCulture) ?? string.Empty
    };

    private static string DescreverFonte(ContribuicaoTipografica? fonte)
    {
        if (fonte is null) return string.Empty;
        if (fonte.Origem == OrigemClassificacao.Base) return "Texto comum";
        var origem = fonte.RegraId is not null ? $"Regra '{fonte.RegraId}'" : fonte.Origem.ToString();
        return $"{origem} · {fonte.CategoriaId} · prioridade {fonte.Prioridade}";
    }

    private void AoAlterarLinguagemTeste(object sender, SelectionChangedEventArgs e)
    {
        var linguagem = ComboLinguagemTeste.SelectedItem?.ToString() ?? "C#";
        var destaque = NoteLanguages.Get(linguagem).Highlighting;
        EditorTeste.SyntaxHighlighting = destaque is not null ? HighlightingManager.Instance.GetDefinition(destaque) : null;
        if (_integrador is null) return;
        LimparStatusAnalise();
        _integrador.SolicitarReclassificacao(imediata: true);
    }

    private void AoRestaurarExemploTeste(object sender, RoutedEventArgs e)
    {
        EditorTeste.Text = CodigoExemploCSharp;
        LimparStatusAnalise();
        _integrador?.SolicitarReclassificacao(imediata: true);
    }

    private void AoLimparTextoTeste(object sender, RoutedEventArgs e)
    {
        EditorTeste.Text = string.Empty;
    }

    private void AoFecharJanela(object sender, RoutedEventArgs e) => Close();

    private void ExibirFeedback(string mensagem, bool ehErro)
    {
        TextoFeedback.Text = mensagem;
        TextoFeedback.Foreground = ehErro ? Brushes.OrangeRed : new SolidColorBrush(Color.FromRgb(141, 230, 166));
    }

    private enum CriterioOrdenacaoListagem
    {
        Categoria = 0,
        Cor = 1,
        Fonte = 2,
        Tamanho = 3,
        Tipo = 4,
        Prioridade = 5
    }

    private sealed record ItemListaCategoria(string Id, string NomeExibicao, string Subtitulo, Brush AmostraCor);
    private sealed record ItemElementoRoslyn(ElementoSintaticoCSharp Elemento, string NomeAmigavel, string NomeTecnico, string CategoriaVinculada, Brush CorStatus, Brush AmostraCor);
    private sealed record ItemRegraManual(string Id, string Resumo, Brush AmostraCor);
    private sealed record ItemBlocoQuebraCabeca(string Descricao, string FragmentoRegex);
    private sealed record OpcaoGrupoPeca(GrupoPecaRegex? Grupo, string Texto)
    {
        public override string ToString() => Texto;
    }
    private sealed record OpcaoEnum<T>(T Valor, string Texto) where T : struct, Enum
    {
        public override string ToString() => Texto;
    }
}

