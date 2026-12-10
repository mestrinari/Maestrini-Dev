using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace MaestriniDev.Windows;

internal static class ImageFiles
{
    internal static event Action<string>? ProjectSaved;

    public const long MaxArchiveBytes = ImageProjectArchive.MaximumExpandedBytes;
    private const long MaxImportedImageBytes = 20L * 1024 * 1024;
    public static void CheckDimensions(int width, int height) { if (width < 1 || height < 1 || width > 8192 || height > 8192 || (long)width * height > 16777216) throw new InvalidOperationException("Use dimensões de 1 a 8192 px e até 16 megapixels. Reduza imagens maiores antes de importar."); }
    public static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Decode(stream);
    }

    public static BitmapSource DecodeFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxImportedImageBytes)
            throw new InvalidOperationException("Cada imagem deve ter no máximo 20 MiB.");

        return Decode(stream);
    }

    private static BitmapSource Decode(Stream stream)
    {
        const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat;
        var decoder = BitmapDecoder.Create(stream, options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (decoder.Frames.Count == 0)
            throw new InvalidDataException("O arquivo não contém uma imagem.");

        var frame = decoder.Frames[0];
        CheckDimensions(frame.PixelWidth, frame.PixelHeight);

        var cached = new CachedBitmap(frame, options, BitmapCacheOption.OnLoad);
        CheckDimensions(cached.PixelWidth, cached.PixelHeight);
        cached.Freeze();
        return cached;
    }

    public static byte[] Png(BitmapSource image)
    {
        using var stream = new MemoryStream();
        WritePng(image, stream);
        return stream.ToArray();
    }

    public static void WritePng(BitmapSource image, Stream output)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }

    public static void AtomicWrite(string path, Action<Stream> write, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, full, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    public static void Save(string path, ImageDocument document, bool notifyProjectSaved = true)
        => Save(path, document, ImageProjectArchive.GetFileRevision(path), notifyProjectSaved);

    public static string Save(string path, ImageDocument document, string? expectedFileRevision, bool notifyProjectSaved = true)
    {
        Validate(document);
        var fullPath = Path.GetFullPath(path);
        var revision = ImageProjectArchive.Save(fullPath, expectedFileRevision, output => WriteProject(output, document));
        if (notifyProjectSaved)
            ProjectSaved?.Invoke(fullPath);
        return revision;
    }
    public static byte[] ProjectBytes(ImageDocument document)
    {
        Validate(document);
        using var output = new MemoryStream(); WriteProject(output, document); return output.ToArray();
    }
    private static void WriteProject(Stream output, ImageDocument document)
    {
        var manifest = JsonSerializer.SerializeToUtf8Bytes(document);
        if (manifest.Length > ImageProjectArchive.MaximumManifestBytes)
            throw new InvalidDataException("Manifesto excede o limite de 32 MiB.");

        var assets = ReferencedAssets(document).ToArray();
        if (assets.Sum(key => (long)document.Assets[key].Length) > MaxArchiveBytes - manifest.Length)
            throw new InvalidDataException("Projeto excede o limite de 256 MiB descompactados.");

        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        using (var stream = archive.CreateEntry(ImageProjectArchive.ManifestName).Open())
            stream.Write(manifest);
        foreach (var key in assets)
        {
            using var stream = archive.CreateEntry(ImageProjectArchive.AssetName(key), CompressionLevel.Fastest).Open();
            stream.Write(document.Assets[key]);
        }
    }
    public static void PruneAssets(ImageDocument document)
    { var used = ReferencedAssets(document).ToHashSet(); foreach (string key in document.Assets.Keys.Where(key => !used.Contains(key)).ToArray()) document.Assets.Remove(key); }
    private static IEnumerable<string> ReferencedAssets(ImageDocument document) => document.Items.Where(i => i.Asset != null).Select(i => i.Asset!).Concat(document.BaseAsset == null ? [] : new[] { document.BaseAsset }).Distinct();
    public static ImageDocument Load(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        return ReadProject(archive);
    }

    public static (ImageDocument Document, string FileRevision) LoadWithRevision(string path)
    {
        using var input = File.OpenRead(path);
        var revision = Convert.ToHexString(SHA256.HashData(input));
        input.Position = 0;
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        return (ReadProject(archive), revision);
    }

    private static ImageDocument ReadProject(ZipArchive archive)
    {
        var entries = ImageProjectArchive.Index(archive);
        ImageDocument document;
        using (var manifest = new MemoryStream(ImageProjectArchive.ReadEntry(entries[ImageProjectArchive.ManifestName]), writable: false))
            document = JsonSerializer.Deserialize<ImageDocument>(manifest) ?? throw new InvalidDataException("Projeto vazio.");

        var assets = ValidateManifest(document);
        var assetEntries = new (string Key, ZipArchiveEntry Entry)[assets.Length];
        for (int index = 0; index < assets.Length; index++)
        {
            if (!entries.TryGetValue(ImageProjectArchive.AssetName(assets[index]), out var entry))
                throw new InvalidDataException("Imagem do projeto ausente.");
            assetEntries[index] = (assets[index], entry);
        }

        foreach (var (key, entry) in assetEntries)
        {
            var data = ImageProjectArchive.ReadEntry(entry);
            if (Convert.ToHexString(SHA256.HashData(data)) != key) throw new InvalidDataException("Imagem do projeto está corrompida.");
            _ = Decode(data);
            document.Assets[key] = data;
        }

        return document;
    }

    public static void Validate(ImageDocument document)
    {
        var assets = ValidateManifest(document);
        long size = 0;
        foreach (var asset in assets)
        {
            if (!document.Assets.TryGetValue(asset, out var data) || data is null)
                throw new InvalidDataException("Imagem ausente.");
            size += data.Length;
        }

        if (size > MaxArchiveBytes) throw new InvalidDataException("Imagens excedem 256 MiB.");
    }

    private static string[] ValidateManifest(ImageDocument document)
    {
        if (document.Version != 1) throw new InvalidDataException("Versão do projeto não suportada.");
        if (!Guid.TryParseExact(document.Id, "N", out _)) throw new InvalidDataException("Identidade do documento inválida.");
        CheckDimensions(document.Width, document.Height);
        if (document.Items == null || document.Steps == null || document.Items.Count > 10000 || document.Steps.Count > 1000) throw new InvalidDataException("Quantidade de objetos ou passos inválida.");
        if (document.Items.Any(i => i == null) || document.Steps.Any(s => s == null)) throw new InvalidDataException("Objeto vazio no projeto.");
        var stepIds = document.Steps.Select(step => step.Id).ToHashSet(StringComparer.Ordinal);
        if (document.Items.Select(i => i.Id).Distinct().Count() != document.Items.Count || stepIds.Count != document.Steps.Count) throw new InvalidDataException("IDs duplicados no projeto.");
        if (document.Steps.Select(s => s.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Steps.Count) throw new InvalidDataException("Códigos de passo duplicados.");
        foreach (var step in document.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || string.IsNullOrWhiteSpace(step.Code) || step.Code.Length > 32 || string.IsNullOrWhiteSpace(step.Name) || step.Name.Length > 80 || step.Description == null || step.Description.Length > 240) throw new InvalidDataException("Passo inválido.");
            _ = ImageRenderer.Brush(step.Color);
        }
        long points = 0;
        foreach (var item in document.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || item.Kind is not ("Pen" or "Eraser" or "Rectangle" or "Line" or "Circle" or "Triangle" or "Text" or "Image") || item.Points == null || item.Text == null || item.Text.Length > 100000) throw new InvalidDataException("Objeto inválido.");
            double[] numbers = [item.X, item.Y, item.Width, item.Height, item.Rotation, item.StrokeWidth, item.FontSize, item.Opacity, item.ObjectOpacity, item.BorderOpacity, item.EraserDensity];
            if (numbers.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1000000) || item.Width < 0 || item.Height < 0 || item.StrokeWidth < 1 || item.StrokeWidth > (item.Kind == "Eraser" ? 300 : 120) || item.FontSize < 10 || item.FontSize > 200 || item.Opacity < 0 || item.Opacity > 1 || item.ObjectOpacity < 0 || item.ObjectOpacity > 1 || item.BorderOpacity < 0 || item.BorderOpacity > 1) throw new InvalidDataException("Geometria inválida.");
            if (item.EraserDensity < 0 || item.EraserDensity > 1 || string.IsNullOrWhiteSpace(item.FontFamily) || item.FontFamily.Length > 256) throw new InvalidDataException("Fonte ou densidade inválida.");
            points += item.Points.Count;
            if (points > 1000000 || item.Points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1000000 || Math.Abs(p.Y) > 1000000)) throw new InvalidDataException("Traço inválido ou muito grande.");
            if (item.StepId != null && !stepIds.Contains(item.StepId)) throw new InvalidDataException("Vínculo de passo inválido.");
            if (item.Kind == "Image" && item.Asset == null) throw new InvalidDataException("Camada sem imagem.");
            _ = ImageRenderer.Brush(item.Color); _ = ImageRenderer.Brush(item.Fill); if (item.TextColor != null) _ = ImageRenderer.Brush(item.TextColor);
        }
        var assets = ReferencedAssets(document).ToArray();
        foreach (var asset in assets)
        {
            if (!ImageProjectArchive.IsAssetKey(asset)) throw new InvalidDataException("Identificador de imagem inválido.");
        }

        return assets;
    }
}

