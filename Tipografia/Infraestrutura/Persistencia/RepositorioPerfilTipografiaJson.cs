using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Persistencia;

/// <summary>
/// Repositório JSON completo para salvar e carregar um <see cref="PerfilTipografia"/>
/// (categorias, mapeamentos Roslyn, regras manuais e estilos personalizados) com escrita atômica.
/// </summary>
public sealed class RepositorioPerfilTipografiaJson : IRepositorioPerfilTipografia
{
    private const int VersaoAtual = 1;
    private const string CodigoCSharp = "CS";
    private static readonly SemaphoreSlim GravacaoPadrao = new(1, 1);

    internal static string CaminhoPadrao(string linguagem) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev",
        EhCSharp(linguagem) ? "TipografiaPadraoCSharp.json" : $"TipografiaPadrao.{Uri.EscapeDataString(linguagem)}.json");

    private static readonly JsonSerializerOptions OpcoesJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<PerfilTipografia?> CarregarAsync(
        string caminhoArquivo,
        CancellationToken cancelamento = default)
    {
        var documento = await LerDocumentoAsync(caminhoArquivo, cancelamento).ConfigureAwait(false);
        return documento is null ? null : ConverterParaPerfil(documento);
    }

    internal async Task<PerfilTipografia?> CarregarPadraoAsync(string caminho, string linguagem, CancellationToken cancelamento = default)
    {
        var documento = await LerDocumentoAsync(caminho, cancelamento).ConfigureAwait(false);
        return documento is not null && PadraoAtivo(documento, linguagem) ? ConverterParaPerfil(documento) : null;
    }

    private static bool PadraoAtivo(DocumentoPerfilJson documento, string linguagem) =>
        documento.LinguagemPadrao is { } codigo
            ? codigo.Equals(linguagem, StringComparison.OrdinalIgnoreCase)
            : EhCSharp(linguagem) && documento.PadraoCSharpAtivo == true;

    private static bool EhCSharp(string? linguagem) => string.Equals(linguagem, CodigoCSharp, StringComparison.OrdinalIgnoreCase);

    private static async Task<DocumentoPerfilJson?> LerDocumentoAsync(string caminhoArquivo, CancellationToken cancelamento)
    {
        if (string.IsNullOrWhiteSpace(caminhoArquivo) || !File.Exists(caminhoArquivo))
            return null;

        var conteudo = await File.ReadAllTextAsync(caminhoArquivo, cancelamento).ConfigureAwait(false);
        var documento = JsonSerializer.Deserialize<DocumentoPerfilJson>(conteudo, OpcoesJson);
        if (documento == null)
            throw new JsonException("O arquivo não contém um perfil tipográfico.");
        if (documento.Formato == RepositorioComposicaoTipografiaJson.Formato)
            throw new JsonException("Selecione um perfil JSON. Composições vinculadas são abertas na janela de composições.");
        if (documento.Versao != VersaoAtual)
            throw new JsonException($"Versão de perfil tipográfico não suportada: {documento.Versao}.");

        return documento;
    }

    private static PerfilTipografia ConverterParaPerfil(DocumentoPerfilJson documento)
    {
        var perfil = PerfilTipografia.CriarVazio(
            string.IsNullOrWhiteSpace(documento.Nome) ? "Perfil Carregado" : documento.Nome,
            documento.Descricao ?? string.Empty,
            documento.UsarAnaliseRoslyn);

        if (documento.Categorias != null)
        {
            foreach (var item in documento.Categorias)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.NomeExibicao)
                    || !Enum.IsDefined(item.Grupo) || !Enum.IsDefined(item.Origem) || perfil.PossuiCategoria(item.Id))
                    throw new JsonException("O perfil contém uma categoria inválida ou duplicada.");

                perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
                    item.Id,
                    item.NomeExibicao,
                    item.Grupo,
                    ConverterParaEstilo(item.EstiloPadrao),
                    item.Descricao ?? string.Empty,
                    item.Prioridade,
                    item.Ativa,
                    item.Origem));
            }
        }

        if (documento.MapeamentosRoslyn != null)
        {
            var elementos = new HashSet<ElementoSintaticoCSharp>();
            foreach (var (elementoTexto, categoriaId) in documento.MapeamentosRoslyn)
            {
                if (!Enum.TryParse<ElementoSintaticoCSharp>(elementoTexto, ignoreCase: true, out var elemento)
                    || !Enum.IsDefined(elemento) || !elementos.Add(elemento)
                    || string.IsNullOrWhiteSpace(categoriaId) || !perfil.PossuiCategoria(categoriaId))
                    throw new JsonException("O perfil contém um mapeamento Roslyn inválido ou duplicado.");

                perfil.MapearElementoRoslyn(elemento, categoriaId);
            }
        }

        if (documento.RegrasManuais != null)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var regra in documento.RegrasManuais)
            {
                if (regra is null || string.IsNullOrWhiteSpace(regra.Id) ||
                    string.IsNullOrWhiteSpace(regra.CategoriaId) ||
                    string.IsNullOrWhiteSpace(regra.PadraoRegex) ||
                    !perfil.PossuiCategoria(regra.CategoriaId) || !Enum.IsDefined(regra.Regiao) || !ids.Add(regra.Id.Trim()))
                    throw new JsonException("O perfil contém uma regra manual inválida ou duplicada.");

                perfil.AdicionarOuAtualizarRegraManual(new RegraManualTipografia(
                    regra.Id,
                    regra.CategoriaId,
                    regra.PadraoRegex,
                    regra.Linguagens,
                    regra.Regiao,
                    regra.GrupoCaptura,
                    regra.Prioridade,
                    regra.IgnorarMaiusculas,
                    regra.Ativa,
                    regra.MargemCaracteresAntes,
                    regra.MargemCaracteresDepois));
            }
        }

        if (documento.EstilosPersonalizados != null)
        {
            var categoriasComEstilo = new HashSet<IdentificadorCategoria>();
            foreach (var (categoriaId, estiloJson) in documento.EstilosPersonalizados)
            {
                if (string.IsNullOrWhiteSpace(categoriaId) || !perfil.PossuiCategoria(categoriaId)
                    || !categoriasComEstilo.Add(categoriaId) || estiloJson is null)
                    throw new JsonException("O perfil contém um estilo personalizado sem categoria válida ou duplicado.");

                perfil.DefinirEstiloPersonalizado(categoriaId, ConverterParaEstilo(estiloJson));
            }
        }

        return perfil;
    }

    public Task SalvarAsync(
        PerfilTipografia perfil,
        string caminhoArquivo,
        CancellationToken cancelamento = default) =>
        SalvarPerfilAsync(perfil, caminhoArquivo, linguagemPadrao: null, cancelamento);

    internal async Task DefinirPadraoAsync(string caminho, string linguagem, PerfilTipografia? perfil, CancellationToken cancelamento = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(linguagem);
        await GravacaoPadrao.WaitAsync(cancelamento).ConfigureAwait(false);
        try
        {
            if (perfil is not null)
            {
                await SalvarPerfilAsync(perfil, caminho, linguagem, cancelamento).ConfigureAwait(false);
                return;
            }

            var salvo = await LerDocumentoAsync(caminho, cancelamento).ConfigureAwait(false);
            if (salvo is null || !PadraoAtivo(salvo, linguagem)) return;
            salvo.LinguagemPadrao = null;
            if (salvo.PadraoCSharpAtivo.HasValue) salvo.PadraoCSharpAtivo = false;
            await GravarJsonAsync(caminho, salvo, OpcoesJson, cancelamento).ConfigureAwait(false);
        }
        finally { GravacaoPadrao.Release(); }
    }

    private static async Task SalvarPerfilAsync(
        PerfilTipografia perfil,
        string caminhoArquivo,
        string? linguagemPadrao,
        CancellationToken cancelamento)
    {
        ArgumentNullException.ThrowIfNull(perfil);
        if (string.IsNullOrWhiteSpace(caminhoArquivo))
            throw new ArgumentException("O caminho do arquivo não pode ser vazio.", nameof(caminhoArquivo));

        cancelamento.ThrowIfCancellationRequested();
        var documento = new DocumentoPerfilJson
        {
            PadraoCSharpAtivo = EhCSharp(linguagemPadrao) ? true : null,
            LinguagemPadrao = EhCSharp(linguagemPadrao) ? null : linguagemPadrao,
            Nome = perfil.Nome,
            Descricao = perfil.Descricao,
            UsarAnaliseRoslyn = perfil.UsarAnaliseRoslyn,
            Categorias = perfil.Categorias.Select(c => new CategoriaJson
            {
                Id = c.Id.Valor,
                NomeExibicao = c.NomeExibicao,
                Descricao = c.Descricao,
                Grupo = c.Grupo,
                EstiloPadrao = ConverterParaJson(c.EstiloPadrao),
                Prioridade = c.Prioridade,
                Ativa = c.Ativa,
                Origem = c.Origem
            }).ToList(),
            MapeamentosRoslyn = perfil.MapeamentosRoslyn.ToDictionary(
                par => par.Key.ToString(),
                par => par.Value.Valor),
            RegrasManuais = perfil.RegrasManuais.Select(r => new RegraManualJson
            {
                Id = r.Id,
                CategoriaId = r.CategoriaId.Valor,
                PadraoRegex = r.PadraoRegex,
                Linguagens = r.Linguagens.ToList(),
                Regiao = r.Regiao,
                GrupoCaptura = r.GrupoCaptura,
                Prioridade = r.Prioridade,
                IgnorarMaiusculas = r.IgnorarMaiusculas,
                Ativa = r.Ativa,
                MargemCaracteresAntes = r.MargemCaracteresAntes,
                MargemCaracteresDepois = r.MargemCaracteresDepois
            }).ToList(),
            EstilosPersonalizados = perfil.EstilosPersonalizados.ToDictionary(
                par => par.Key.Valor,
                par => ConverterParaJson(par.Value))
        };

        await GravarJsonAsync(caminhoArquivo, documento, OpcoesJson, cancelamento).ConfigureAwait(false);
    }

    internal static async Task GravarJsonAsync<T>(string caminho, T documento, JsonSerializerOptions opcoes, CancellationToken cancelamento)
    {
        cancelamento.ThrowIfCancellationRequested();
        var destino = Path.GetFullPath(caminho);
        var diretorio = Path.GetDirectoryName(destino)!;
        Directory.CreateDirectory(diretorio);
        var arquivoTemporario = Path.Combine(diretorio, $".tipografia-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(arquivoTemporario, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, options: FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, documento, opcoes, cancelamento).ConfigureAwait(false);
                await stream.FlushAsync(cancelamento).ConfigureAwait(false);
            }
            cancelamento.ThrowIfCancellationRequested();
            File.Move(arquivoTemporario, destino, overwrite: true);
        }
        finally
        {
            try { File.Delete(arquivoTemporario); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static EstiloTipografico ConverterParaEstilo(EstiloJson? json)
    {
        if (json == null)
            return EstiloTipografico.Vazio;

        return new EstiloTipografico(
            familiaFonte: json.FamiliaFonte,
            tamanhoFonte: json.TamanhoFonte,
            pesoFonte: json.PesoFonte,
            corHex: json.CorHex,
            italico: json.Italico,
            sublinhado: json.Sublinhado,
            corFundoHex: json.CorFundoHex,
            tachado: json.Tachado);
    }

    private static EstiloJson ConverterParaJson(EstiloTipografico estilo) => new()
    {
        FamiliaFonte = estilo.FamiliaFonte,
        TamanhoFonte = estilo.TamanhoFonte,
        PesoFonte = estilo.PesoFonte,
        CorHex = estilo.CorHex,
        Italico = estilo.Italico,
        Sublinhado = estilo.Sublinhado,
        CorFundoHex = estilo.CorFundoHex,
        Tachado = estilo.Tachado
    };

    private sealed class DocumentoPerfilJson
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Formato { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? PadraoCSharpAtivo { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LinguagemPadrao { get; set; }
        public int Versao { get; set; } = VersaoAtual;
        public string Nome { get; set; } = string.Empty;
        public string? Descricao { get; set; }
        public bool UsarAnaliseRoslyn { get; set; } = true;
        public List<CategoriaJson>? Categorias { get; set; }
        public Dictionary<string, string>? MapeamentosRoslyn { get; set; }
        public List<RegraManualJson>? RegrasManuais { get; set; }
        public Dictionary<string, EstiloJson>? EstilosPersonalizados { get; set; }
    }

    private sealed class CategoriaJson
    {
        public string Id { get; set; } = string.Empty;
        public string NomeExibicao { get; set; } = string.Empty;
        public string? Descricao { get; set; }
        public GrupoCategoria Grupo { get; set; } = GrupoCategoria.Personalizado;
        public EstiloJson? EstiloPadrao { get; set; }
        public int Prioridade { get; set; }
        public bool Ativa { get; set; } = true;
        public OrigemClassificacao Origem { get; set; } = OrigemClassificacao.RoslynSintatico;
    }

    private sealed class RegraManualJson
    {
        public string Id { get; set; } = string.Empty;
        public string CategoriaId { get; set; } = string.Empty;
        public string PadraoRegex { get; set; } = string.Empty;
        public List<string>? Linguagens { get; set; }
        public RegiaoCodigo Regiao { get; set; } = RegiaoCodigo.Qualquer;
        public string? GrupoCaptura { get; set; }
        public int Prioridade { get; set; } = 50;
        public bool IgnorarMaiusculas { get; set; }
        public bool Ativa { get; set; } = true;
        public int MargemCaracteresAntes { get; set; }
        public int MargemCaracteresDepois { get; set; }
    }

    private sealed class EstiloJson
    {
        public string? FamiliaFonte { get; set; }
        public double? TamanhoFonte { get; set; }
        public string? PesoFonte { get; set; }
        public string? CorHex { get; set; }
        public bool? Italico { get; set; }
        public bool? Sublinhado { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CorFundoHex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Tachado { get; set; }
    }
}

