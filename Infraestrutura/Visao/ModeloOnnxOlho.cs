using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace MaestriniDev.Infraestrutura.Visao;

internal sealed record TensorOnnxOlho(string Nome, string Tipo, int[] Dimensoes);
internal sealed record DescricaoOnnxOlho(string Arquivo, int Bytes, string Sha256, TensorOnnxOlho Entrada, TensorOnnxOlho[] Saidas);

internal sealed record ManifestoOnnxOlho(string Revisao, string OnnxRuntime, DescricaoOnnxOlho Palma, DescricaoOnnxOlho Mao)
{
    public static ManifestoOnnxOlho Ler()
    {
        using var recurso = typeof(ManifestoOnnxOlho).Assembly.GetManifestResourceStream("Panda.Olho.Modelos")
            ?? throw new InvalidDataException("O manifesto dos modelos do Olho está indisponível.");
        return JsonSerializer.Deserialize<ManifestoOnnxOlho>(recurso, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("O manifesto dos modelos do Olho está vazio.");
    }
}

internal sealed class ModeloOnnxOlho : IDisposable
{
    private readonly InferenceSession _sessao;
    private readonly string[] _nomesEntrada;
    private readonly OrtValue[] _valoresEntrada;
    private readonly string[] _nomesSaida;

    private ModeloOnnxOlho(InferenceSession sessao, DescricaoOnnxOlho descricao)
    {
        _sessao = sessao;
        _nomesEntrada = [descricao.Entrada.Nome];
        _nomesSaida = [.. descricao.Saidas.Take(2).Select(saida => saida.Nome)];
        int[] dimensoes = descricao.Entrada.Dimensoes;
        Entrada = new float[dimensoes.Aggregate(1, (total, dimensao) => checked(total * dimensao))];
        _valoresEntrada = [OrtValue.CreateTensorValueFromMemory(Entrada, [.. dimensoes.Select(dimensao => (long)dimensao)])];
    }

    public float[] Entrada { get; }

    public static ModeloOnnxOlho Abrir(string diretorio, DescricaoOnnxOlho descricao, SessionOptions opcoes)
    {
        InferenceSession? sessao = null;
        try
        {
            byte[] modelo = LerVerificado(Path.Combine(diretorio, descricao.Arquivo), descricao);
            sessao = new InferenceSession(modelo, opcoes);
            ValidarMetadados(sessao.InputMetadata, [descricao.Entrada]);
            ValidarMetadados(sessao.OutputMetadata, descricao.Saidas);
            return new ModeloOnnxOlho(sessao, descricao);
        }
        catch (Exception erro)
        {
            sessao?.Dispose();
            throw new InvalidDataException($"Modelo {descricao.Arquivo}: {erro.Message}", erro);
        }
    }

    internal static byte[] LerVerificado(string caminho, DescricaoOnnxOlho descricao)
    {
        using var arquivo = File.OpenRead(caminho);
        Span<byte> prefixo = stackalloc byte[8];
        int lido = arquivo.ReadAtLeast(prefixo, prefixo.Length, throwOnEndOfStream: false);
        if (prefixo[..lido].SequenceEqual("version "u8))
            throw new InvalidDataException("O arquivo é um ponteiro Git LFS. Instale o binário ONNX completo.");

        if (arquivo.Length != descricao.Bytes)
            throw new InvalidDataException("O tamanho difere do manifesto.");

        arquivo.Position = 0;
        byte[] dados = new byte[descricao.Bytes];
        arquivo.ReadExactly(dados);
        if (!Convert.ToHexString(SHA256.HashData(dados)).Equals(descricao.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O SHA-256 difere do manifesto.");

        return dados;
    }

    internal static void ValidarMetadados(IReadOnlyDictionary<string, NodeMetadata> metadados,
        IReadOnlyCollection<TensorOnnxOlho> esperados)
    {
        if (metadados.Count != esperados.Count)
            throw new InvalidDataException("A quantidade de tensores difere do contrato.");

        foreach (var tensor in esperados)
        {
            if (!metadados.TryGetValue(tensor.Nome, out var meta) || !meta.IsTensor || tensor.Tipo != "float32" ||
                meta.ElementType != typeof(float) || !meta.Dimensions.SequenceEqual(tensor.Dimensoes))
                throw new InvalidDataException($"Tensor {tensor.Nome} incompatível com o contrato {tensor.Tipo} [{string.Join(", ", tensor.Dimensoes)}].");
        }
    }

    public IDisposableReadOnlyCollection<OrtValue> Executar(RunOptions opcoes) =>
        _sessao.Run(opcoes, _nomesEntrada, _valoresEntrada, _nomesSaida);

    public void Dispose()
    {
        _valoresEntrada[0].Dispose();
        _sessao.Dispose();
    }
}
