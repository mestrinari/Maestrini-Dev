using System.IO.Compression;
using MaestriniDev.Windows;

var asset = ImageProjectArchive.AssetName(new string('A', 64));
using (var archive = CreateArchive(zip =>
{
    AddEntry(zip, ImageProjectArchive.ManifestName, "{}"u8);
    AddEntry(zip, asset, [1, 2, 3]);
}))
{
    var entries = ImageProjectArchive.Index(archive);
    Check(entries.Count == 2 && ImageProjectArchive.ReadEntry(entries[asset]).SequenceEqual(new byte[] { 1, 2, 3 }),
        "o índice mantém o manifesto e os bytes da imagem");
}

using (var archive = CreateArchive(zip =>
{
    AddEntry(zip, ImageProjectArchive.ManifestName, "{}"u8);
    AddEntry(zip, ImageProjectArchive.ManifestName, "{}"u8);
}))
{
    ExpectInvalid(() => ImageProjectArchive.Index(archive), "entradas duplicadas", "rejeita dois manifestos");
}

using (var archive = CreateArchive(zip =>
{
    AddEntry(zip, ImageProjectArchive.ManifestName, "{}"u8);
    AddEntry(zip, asset, [1]);
    AddEntry(zip, asset.ToLowerInvariant(), [2]);
}))
{
    ExpectInvalid(() => ImageProjectArchive.Index(archive), "entradas duplicadas", "rejeita imagens com nomes equivalentes");
}

using (var archive = CreateArchive(zip =>
{
    AddEntry(zip, ImageProjectArchive.ManifestName, "{}"u8);
    AddEntry(zip, "assets/../extra.png", [1]);
}))
{
    ExpectInvalid(() => ImageProjectArchive.Index(archive), "caminho inválido", "rejeita caminhos fora do formato do projeto");
}

using (var archive = CreateArchive(zip =>
{
    using var manifest = zip.CreateEntry(ImageProjectArchive.ManifestName, CompressionLevel.Fastest).Open();
    var block = new byte[64 * 1024];
    for (int remaining = ImageProjectArchive.MaximumManifestBytes; remaining > 0; remaining -= block.Length)
        manifest.Write(block);
    manifest.WriteByte(0);
}))
{
    ExpectInvalid(() => ImageProjectArchive.Index(archive), "limite de 32 MiB", "rejeita um manifesto acima do limite");
}

using (var payload = new MemoryStream([1, 2]))
    ExpectInvalid(() => ImageProjectArchive.ReadExactEntry(payload, 3), "incompleta", "rejeita uma entrada truncada");
using (var payload = new MemoryStream([1, 2, 3]))
    ExpectInvalid(() => ImageProjectArchive.ReadExactEntry(payload, 2), "excede o tamanho", "rejeita bytes além do tamanho declarado");

static ZipArchive CreateArchive(Action<ZipArchive> populate)
{
    var buffer = new MemoryStream();
    using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        populate(zip);
    buffer.Position = 0;
    return new ZipArchive(buffer, ZipArchiveMode.Read);
}

static void AddEntry(ZipArchive archive, string name, ReadOnlySpan<byte> bytes)
{
    using var stream = archive.CreateEntry(name).Open();
    stream.Write(bytes);
}

static void ExpectInvalid(Action action, string reason, string description)
{
    try
    {
        action();
    }
    catch (InvalidDataException error)
    {
        Check(error.Message.Contains(reason, StringComparison.Ordinal), description);
        return;
    }

    throw new InvalidOperationException($"FAIL: {description}");
}

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL: {description}");
    Console.WriteLine($"PASS: {description}");
}
