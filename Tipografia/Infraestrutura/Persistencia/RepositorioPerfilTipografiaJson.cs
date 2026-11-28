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
    private static readonly JsonSerializerOptions OpcoesJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<PerfilTipografia?> CarregarAsync(
        string caminhoArquivo,
        CancellationToken cancelamento = default)
    {
        if (string.IsNullOrWhiteSpace(caminhoArquivo) || !File.Exists(caminhoArquivo))
            return null;

        var conteudo = await File.ReadAllTextAsync(caminhoArquivo, cancelamento).ConfigureAwait(false);
        var documento = JsonSerializer.Deserialize<DocumentoPerfilJson>(conteudo, OpcoesJson);
        if (documento == null)
            return null;

        var perfil = PerfilTipografia.CriarVazio(
            string.IsNullOrWhiteSpace(documento.Nome) ? "Perfil Carregado" : documento.Nome,
            documento.Descricao ?? string.Empty,
            documento.UsarAnaliseRoslyn);

        if (documento.Categorias != null)
        {
            foreach (var item in documento.Categorias)
            {
                if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.NomeExibicao))
                    continue;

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
            foreach (var (elementoTexto, categoriaId) in documento.MapeamentosRoslyn)
            {
                if (Enum.TryParse<ElementoSintaticoCSharp>(elementoTexto, ignoreCase: true, out var elemento) &&
                    !string.IsNullOrWhiteSpace(categoriaId) &&
                    perfil.PossuiCategoria(categoriaId))
                {
                    perfil.MapearElementoRoslyn(elemento, categoriaId);
                }
            }
        }

        if (documento.RegrasManuais != null)
        {
            foreach (var regra in documento.RegrasManuais)
            {
                if (string.IsNullOrWhiteSpace(regra.Id) ||
                    string.IsNullOrWhiteSpace(regra.CategoriaId) ||
                    string.IsNullOrWhiteSpace(regra.PadraoRegex) ||
                    !perfil.PossuiCategoria(regra.CategoriaId))
                {
                    continue;
                }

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
            foreach (var (categoriaId, estiloJson) in documento.EstilosPersonalizados)
            {
                if (!string.IsNullOrWhiteSpace(categoriaId) && perfil.PossuiCategoria(categoriaId))
                {
                    perfil.DefinirEstiloPersonalizado(categoriaId, ConverterParaEstilo(estiloJson));
                }
            }
        }

        return perfil;
    }

    public async Task SalvarAsync(
        PerfilTipografia perfil,
        string caminhoArquivo,
        CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(perfil);
        if (string.IsNullOrWhiteSpace(caminhoArquivo))
            throw new ArgumentException("O caminho do arquivo não pode ser vazio.", nameof(caminhoArquivo));

        var diretorio = Path.GetDirectoryName(caminhoArquivo);
        if (!string.IsNullOrWhiteSpace(diretorio))
            Directory.CreateDirectory(diretorio);

        var documento = new DocumentoPerfilJson
        {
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

        var json = JsonSerializer.Serialize(documento, OpcoesJson);
        var arquivoTemporario = caminhoArquivo + ".tmp";

        await File.WriteAllTextAsync(arquivoTemporario, json, cancelamento).ConfigureAwait(false);
        File.Move(arquivoTemporario, caminhoArquivo, overwrite: true);
    }

    private static EstiloTipografico ConverterParaEstilo(EstiloJson? json)
    {
        if (json == null)
            return EstiloTipografico.Vazio;

        return new EstiloTipografico(
            familiaFonte: json.FamiliaFonte,
            tamanhoFonte: json.TamanhoFonte is >= 6 and <= 128 ? json.TamanhoFonte : null,
            pesoFonte: json.PesoFonte,
            corHex: json.CorHex,
            italico: json.Italico,
            sublinhado: json.Sublinhado);
    }

    private static EstiloJson ConverterParaJson(EstiloTipografico estilo) => new()
    {
        FamiliaFonte = estilo.FamiliaFonte,
        TamanhoFonte = estilo.TamanhoFonte,
        PesoFonte = estilo.PesoFonte,
        CorHex = estilo.CorHex,
        Italico = estilo.Italico,
        Sublinhado = estilo.Sublinhado
    };

    private sealed class DocumentoPerfilJson
    {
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
    }
}

