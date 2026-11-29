using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Tipografia.Aplicacao.Servicos;
using MaestriniDev.Tipografia.Dominio.Entidades;

namespace MaestriniDev.Tipografia.Infraestrutura.Persistencia;

internal sealed class RepositorioComposicaoTipografiaJson
{
    internal const string Formato = "MaestriniDev.Tipografia.Composicao";
    internal const string Extensao = ".composicao-tipografica";
    private const int Versao = 1;
    private static readonly StringComparer ComparadorCaminhos =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly JsonSerializerOptions Opcoes = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly RepositorioPerfilTipografiaJson _perfis = new();

    public async Task<IReadOnlyList<string>> CarregarAsync(string caminho, CancellationToken cancelamento = default)
    {
        var arquivo = CaminhoLocal(caminho, Environment.CurrentDirectory);
        var json = await File.ReadAllTextAsync(arquivo, cancelamento).ConfigureAwait(false);
        var documento = JsonSerializer.Deserialize<Documento>(json, Opcoes);
        if (documento is not { Formato: Formato, Versao: Versao, Camadas: not null })
            throw new JsonException("Formato ou versão da composição tipográfica inválida.");

        return NormalizarCamadas(documento.Camadas, Path.GetDirectoryName(arquivo)!, arquivo);
    }

    public async Task SalvarAsync(string caminho, IReadOnlyList<string> camadas, CancellationToken cancelamento = default)
    {
        var arquivo = CaminhoLocal(caminho, Environment.CurrentDirectory);
        if (!arquivo.EndsWith(Extensao, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Use a extensão {Extensao} para salvar a composição.", nameof(caminho));

        var diretorio = Path.GetDirectoryName(arquivo)!;
        var referencias = NormalizarCamadas(camadas, Environment.CurrentDirectory, arquivo);
        await ResolverAsync(referencias, cancelamento).ConfigureAwait(false);
        var documento = new Documento(Formato, Versao, referencias
            .Select(referencia => Path.GetRelativePath(diretorio, referencia)).ToArray());
        await RepositorioPerfilTipografiaJson.GravarJsonAsync(arquivo, documento, Opcoes, cancelamento).ConfigureAwait(false);
    }

    public async Task<PerfilTipografia> ResolverAsync(IReadOnlyList<string> camadas, CancellationToken cancelamento = default)
    {
        var referencias = NormalizarCamadas(camadas, Environment.CurrentDirectory);
        PerfilTipografia? perfil = null;
        foreach (var referencia in referencias)
        {
            cancelamento.ThrowIfCancellationRequested();
            PerfilTipografia? camada;
            try
            {
                camada = await _perfis.CarregarAsync(referencia, cancelamento).ConfigureAwait(false);
            }
            catch (Exception erro) when (erro is JsonException or IOException or ArgumentException or UnauthorizedAccessException)
            {
                throw new IOException($"Não foi possível ler a camada '{referencia}'. {erro.Message}", erro);
            }
            if (camada is null)
                throw new FileNotFoundException($"Camada não encontrada: '{referencia}'.", referencia);

            perfil = perfil is null ? camada : CompositorPerfisTipografia.Sobrepor(perfil, camada);
        }
        return perfil!;
    }

    private static string[] NormalizarCamadas(IReadOnlyList<string> camadas, string diretorio, string? destino = null)
    {
        if (camadas.Count == 0) throw new JsonException("Adicione pelo menos um perfil à composição.");

        var referencias = new string[camadas.Count];
        var vistas = new HashSet<string>(ComparadorCaminhos);
        for (var i = 0; i < camadas.Count; i++)
        {
            var referencia = CaminhoLocal(camadas[i], diretorio);
            if (ComparadorCaminhos.Equals(referencia, destino))
                throw new JsonException("Uma composição não pode usar o próprio arquivo como camada.");
            if (!vistas.Add(referencia))
                throw new JsonException($"Camada repetida: '{referencia}'.");
            referencias[i] = referencia;
        }
        return referencias;
    }

    private static string CaminhoLocal(string? caminho, string diretorio)
    {
        if (string.IsNullOrWhiteSpace(caminho) || caminho.StartsWith(@"\\", StringComparison.Ordinal)
            || caminho.StartsWith("//", StringComparison.Ordinal)
            || (Path.IsPathRooted(caminho) && !Path.IsPathFullyQualified(caminho))
            || (Uri.TryCreate(caminho, UriKind.Absolute, out var uri) && (!uri.IsFile || uri.IsUnc)))
            throw new JsonException("Use um caminho local para a composição e suas camadas.");

        return Path.GetFullPath(caminho, diretorio);
    }

    private sealed record Documento(string Formato, int Versao, string[] Camadas);
}
