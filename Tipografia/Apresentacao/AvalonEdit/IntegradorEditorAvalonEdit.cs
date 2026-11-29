using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using MaestriniDev.Tipografia.Aplicacao.Coordenadores;
using MaestriniDev.Tipografia.Aplicacao.Modelos;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Infraestrutura.RegrasManuais;
using MaestriniDev.Tipografia.Infraestrutura.Roslyn;

namespace MaestriniDev.Tipografia.Apresentacao.AvalonEdit;

/// <summary>
/// Fachada pronta para conectar um <see cref="TextEditor"/> do AvalonEdit à nova
/// arquitetura DDD de tipografia (Roslyn + Regras Manuais + Perfil personalizável).
/// </summary>
public sealed class IntegradorEditorAvalonEdit : IDisposable
{
    private readonly TextEditor _editor;
    private readonly Func<string> _obterLinguagemAtual;
    private readonly List<SobreposicaoSelecao> _selecoes = new();
    private long _versaoDocumento;
    private ITextSourceVersion? _versaoTexto;
    private InstantaneoDocumento? _instantaneo;
    private bool _descartado;

    public CoordenadorTipografiaDocumento Coordenador { get; }
    public TransformadorTipografiaAvalonEdit Transformador { get; }
    public IReadOnlyList<SobreposicaoSelecao> SelecoesManuais => _selecoes;

    public IntegradorEditorAvalonEdit(
        TextEditor editor,
        Func<string> obterLinguagemAtual,
        PerfilTipografia perfilInicial,
        OpcoesCoordenadorTipografia? opcoes = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(obterLinguagemAtual);
        ArgumentNullException.ThrowIfNull(perfilInicial);

        _editor = editor;
        _obterLinguagemAtual = obterLinguagemAtual;

        var analisador = new AnalisadorSintaticoRoslyn();
        var classificador = new ClassificadorSintaticoRoslyn(analisador);
        var motorManuais = new MotorRegrasManuaisRegex();
        var servico = new ServicoClassificacaoTipografia([classificador], motorManuais);

        Coordenador = new CoordenadorTipografiaDocumento(servico, perfilInicial, opcoes);
        Transformador = new TransformadorTipografiaAvalonEdit(
            () => Coordenador.PerfilAtual,
            () => Coordenador.UltimoResultado,
            () => _selecoes);

        Coordenador.ClassificacaoAtualizada += AoAtualizarClassificacao;
        _editor.TextChanged += AoAlterarDocumento;

        GarantirTransformadorPorUltimo();
        SolicitarReclassificacao(imediata: true);
    }

    public void DefinirPerfil(PerfilTipografia novoPerfil)
    {
        Coordenador.DefinirPerfil(novoPerfil, CriarInstantaneoAtual());
        RedesenharEditor();
    }

    public void AdicionarSelecaoManual(SobreposicaoSelecao selecao)
    {
        ArgumentNullException.ThrowIfNull(selecao);
        _selecoes.Add(selecao);
        RedesenharEditor();
    }

    public void LimparSelecoesManuais()
    {
        if (_selecoes.Count == 0)
            return;

        _selecoes.Clear();
        RedesenharEditor();
    }

    public void SolicitarReclassificacao(bool imediata = false)
    {
        if (_descartado)
            return;

        Coordenador.SolicitarAtualizacao(CriarInstantaneoAtual(), imediata);
    }

    public void GarantirTransformadorPorUltimo()
    {
        var transformadores = _editor.TextArea.TextView.LineTransformers;
        if (transformadores.Contains(Transformador))
            transformadores.Remove(Transformador);
        transformadores.Add(Transformador);
        RedesenharEditor();
    }

    private InstantaneoDocumento CriarInstantaneoAtual()
    {
        var linguagem = _obterLinguagemAtual() ?? string.Empty;
        var versaoTexto = _editor.Document?.Version;
        if (_instantaneo is not null && ReferenceEquals(_versaoTexto, versaoTexto) && _instantaneo.Linguagem == linguagem)
            return _instantaneo;

        var versao = Interlocked.Increment(ref _versaoDocumento);
        _versaoTexto = versaoTexto;
        return _instantaneo = new InstantaneoDocumento(_editor.Text ?? string.Empty, linguagem, versao);
    }

    private void AoAlterarDocumento(object? sender, EventArgs e)
    {
        if (_selecoes.Count > 0)
            _selecoes.Clear();

        SolicitarReclassificacao(imediata: false);
    }

    private void AoAtualizarClassificacao(object? sender, ResultadoClassificacao resultado)
    {
        if (_descartado)
            return;

        _editor.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            if (Coordenador.EhResultadoAtual(resultado))
                RedesenharEditor();
        });
    }

    private void RedesenharEditor()
    {
        if (_descartado)
            return;

        _editor.TextArea.TextView.Redraw();
    }

    public void Dispose()
    {
        if (_descartado)
            return;

        _descartado = true;
        _editor.TextChanged -= AoAlterarDocumento;
        Coordenador.ClassificacaoAtualizada -= AoAtualizarClassificacao;
        _editor.TextArea.TextView.LineTransformers.Remove(Transformador);
        Coordenador.Dispose();
    }
}

