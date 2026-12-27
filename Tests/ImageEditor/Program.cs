using MaestriniDev.Windows;
using MaestriniDev.Services;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class Program
{
    private static int _checks;
    private static readonly string Output = Path.Combine(AppContext.BaseDirectory, "artifacts");
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--interactive")) { new Application().Run(new Page1Window()); return 0; }
        try
        {
            Directory.CreateDirectory(Output);
            TestAlphaOrder(); TestTrackingMarkerOrder(); TestGeometry(); TestHistory(); TestPersistence(); TestImageDecodeLimits();
            TestManifestValidationBeforeAssets(); TestBitmapCache(); TestPngExport(); TestDrafts();
            TestDraftQueue(); TestWindow();
            Console.WriteLine($"PASS: {_checks} checks. Artifacts: {Output}"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    private static void Check(bool condition, string name)
    { if (!condition) throw new Exception("FAIL: " + name); _checks++; Console.WriteLine("PASS: " + name); }
    private static byte[] Pixel(BitmapSource bitmap, int x, int y)
    { var pixel = new byte[4]; bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel; }
    private static ImageItem Rect(double x, double y, double w, double h, string color) => new() { Kind = "Rectangle", X = x, Y = y, Width = w, Height = h, Color = color, Fill = color, Opacity = 1 };
    private static void TestAlphaOrder()
    {
        var document = new ImageDocument { Width = 100, Height = 80 };
        var red = ImageRenderer.Raster(100, 80, dc => dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 100, 80)));
        document.BaseAsset = "base";
        document.Items.Add(new ImageItem { Kind = "Eraser", StrokeWidth = 20, Points = [new(10, 40), new(90, 40)] });
        document.Items.Add(Rect(40, 30, 20, 20, "#0000FF"));
        var rendered = ImageRenderer.Render(document, _ => red, false);
        Check(Pixel(rendered, 20, 40)[3] == 0, "eraser clears base alpha");
        Check(Pixel(rendered, 50, 40)[0] == 255 && Pixel(rendered, 50, 40)[3] == 255, "later layer survives eraser");
        Check(Pixel(rendered, 10, 10)[2] == 255, "base outside eraser preserved");
        document.Items.Reverse();
        rendered = ImageRenderer.Render(document, _ => red, false);
        Check(Pixel(rendered, 50, 40)[3] == 0, "reordering changes eraser scope");
        File.WriteAllBytes(Path.Combine(Output, "eraser.png"), ImageFiles.Png(rendered));
    }
    private static void TestTrackingMarkerOrder()
    {
        var red = new ImageStep { Code = "P1", Name = "Primeira", Color = "#FF0000" };
        var blue = new ImageStep { Code = "P2", Name = "Segunda", Color = "#0000FF" };
        var erasure = new ImageStep { Code = "P3", Name = "Borracha", Color = "#00FF00" };
        var blueLayer = Rect(40, 60, 20, 20, "transparent");
        blueLayer.StepId = blue.Id;
        var redLayer = Rect(40, 60, 20, 20, "transparent");
        redLayer.StepId = red.Id;
        var document = new ImageDocument
        {
            Width = 600,
            Height = 400,
            Steps = [red, erasure, blue],
            Items = [blueLayer, redLayer, new ImageItem { Kind = "Eraser", StepId = erasure.Id, X = 150, Y = 150 }]
        };

        var overlay = ImageRenderer.Render(document, _ => throw new InvalidOperationException("Unexpected image"), overlay: true);
        Check(Pixel(overlay, 47, 60).SequenceEqual(new byte[] { 255, 0, 0, 255 }),
            "overlapping markers follow step order even when layer order differs");
        Check(Pixel(overlay, 157, 150)[3] == 0, "an eraser-only step adds no tracking marker");
    }

    private static void TestGeometry()
    {
        foreach (double angle in new[] { 0d, 45, 90, 180, 270 })
        {
            var original = Rect(50, 70, 120, 80, "#123456"); original.Rotation = angle;
            Check(ImageGeometry.Hit(original, ImageGeometry.Center(original), 0), $"hit rotated center {angle}");
            for (int handle = 0; handle < 8; handle++)
            {
                var changed = original.Clone(); int opposite = (handle + 4) % 8;
                var fixedPoint = ImageGeometry.Handles(original, 28)[opposite];
                ImageGeometry.Resize(changed, original, handle, new Vector(14, 9));
                var after = ImageGeometry.Handles(changed, 28)[opposite];
                Check((fixedPoint - after).Length < .00001, $"opposite handle fixed: {angle}/{handle}");
            }
        }
        var text = new ImageItem { Kind = "Text", Text = "Linha 1\nLinha 2", FontSize = 36, Rotation = 45 };
        var copy = text.Clone();
        ImageGeometry.Resize(copy, text, 4, new Vector(30, 20)); var firstSize = copy.FontSize;
        ImageGeometry.Resize(copy, text, 4, new Vector(30, 20));
        Check(copy.FontSize == firstSize, "text resizing does not accumulate scale");
        Check(ImageGeometry.Bounds(text).Height > 50, "multiline text measured");
    }
    private static void TestHistory()
    {
        var doc = new ImageDocument(); var history = new ImageHistory(); history.Reset(doc);
        doc.Steps.Add(new ImageStep { Code = "P1", Name = "Original" }); history.Push(doc);
        doc.Steps[0].Name = "Changed"; doc.Width = 500; history.Push(doc);
        var previous = history.Undo()!;
        Check(previous.Steps[0].Name == "Original" && previous.Width == 1200, "undo restores steps and dimensions");
        previous.Steps[0].Name = "Branch"; history.Push(previous);
        Check(!history.CanRedo, "new operation discards redo");
        history.Reset(doc);
        for (int n = 0; n < 70; n++) { doc.Width = 100 + n; history.Push(doc); }
        int count = 0; while (history.CanUndo) { history.Undo(); count++; }
        Check(count == 49, "history bounded to 50 snapshots");
    }
    private static void TestPersistence()
    {
        var doc = new ImageDocument { Width = 600, Height = 400 };
        var image = ImageRenderer.Raster(20, 20, dc => dc.DrawRectangle(Brushes.Lime, null, new Rect(0, 0, 20, 20)));
        var bytes = ImageFiles.Png(image); var key = Convert.ToHexString(SHA256.HashData(bytes)); doc.Assets[key] = bytes;
        var step = new ImageStep { Code = "P1", Name = "Teste", Description = "Descrição local" }; doc.Steps.Add(step);
        doc.Items.Add(new ImageItem { Kind = "Image", Asset = key, Width = 20, Height = 20, Rotation = 45, StepId = step.Id });
        doc.Items.Add(new ImageItem { Kind = "Text", Text = "Olá\nMundo", X = 60, Y = 60 });
        var path = Path.Combine(Output, "roundtrip.maimage"); ImageFiles.Save(path, doc); var loaded = ImageFiles.Load(path);
        Check(loaded.Items.Count == 2 && loaded.Items[0].Rotation == 45 && loaded.Items[0].StepId == step.Id, "roundtrip preserves objects and links");
        Check(loaded.Assets[key].SequenceEqual(bytes) && loaded.Items[1].Text == "Olá\nMundo", "roundtrip preserves image bytes and text");
        var before = ImageFiles.Png(ImageRenderer.Render(doc, _ => image, true));
        var after = ImageFiles.Png(ImageRenderer.Render(loaded, asset => ImageFiles.Decode(loaded.Assets[asset]), true));
        Check(before.SequenceEqual(after), "roundtrip rendered pixels identical");
        try { ImageFiles.AtomicWrite(path, stream => throw new IOException("simulated")); } catch (IOException) { }
        Check(ImageFiles.Load(path).Items.Count == 2, "failed save preserves existing project");
        loaded.Items[0].X = double.NaN; bool rejected = false;
        try { ImageFiles.Validate(loaded); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "invalid geometry rejected");
        var tiny = new ImageDocument { Width = 1, Height = 1, Steps = [step], Items = [Rect(0, 0, 1, 1, "Red")] }; tiny.Items[0].StepId = step.Id;
        Check(ImageRenderer.Render(tiny, _ => image, true).PixelWidth == 1, "overlay handles one pixel document");
    }
    private static void TestImageDecodeLimits()
    {
        using var directory = new TemporaryImageFiles();
        var path = Path.Combine(directory.Path, "pixels.png");
        byte[] pixels = [30, 20, 10, 128, 100, 110, 120, 255];
        var source = BitmapSource.Create(2, 1, 144, 120, PixelFormats.Bgra32, null, pixels, 8);
        File.WriteAllBytes(path, ImageFiles.Png(source));

        var decoded = ImageFiles.DecodeFile(path);
        File.Delete(path);
        var decodedPixels = new byte[pixels.Length];
        var readable = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
        readable.CopyPixels(decodedPixels, 8, 0);
        Check(decoded.IsFrozen && decoded.PixelWidth == 2 && decoded.PixelHeight == 1 &&
              Math.Abs(decoded.DpiX - 144) < 0.1 && Math.Abs(decoded.DpiY - 120) < 0.1 &&
              decodedPixels.SequenceEqual(pixels), "decoded PNG preserves pixels, alpha and DPI after closing the file");

        const int invalidWidth = 8193;
        var wide = BitmapSource.Create(invalidWidth, 1, 96, 96, PixelFormats.Gray8, null,
            new byte[invalidWidth], invalidWidth);
        var rejected = false;
        try { ImageFiles.Decode(ImageFiles.Png(wide)); }
        catch (InvalidOperationException error) when (error.Message.Contains("8192 px")) { rejected = true; }
        Check(rejected, "oversized dimensions are rejected even when the encoded PNG is small");

        using (var oversized = File.Create(path))
            oversized.SetLength(20L * 1024 * 1024 + 1);
        rejected = false;
        try { ImageFiles.DecodeFile(path); }
        catch (InvalidOperationException error) when (error.Message.Contains("20 MiB")) { rejected = true; }
        Check(rejected, "the import path enforces the file byte limit before decoding");
    }

    private static void TestManifestValidationBeforeAssets()
    {
        using var directory = new TemporaryImageFiles();
        var path = Path.Combine(directory.Path, "validation.maimage");
        var firstKey = new string('A', 64);
        var missingKey = new string('B', 64);
        var document = new ImageDocument
        {
            Items = [new ImageItem { Kind = "Image", Asset = firstKey, StepId = "passo-ausente" }]
        };

        void WriteFixture()
        {
            using var file = File.Create(path);
            using var archive = new ZipArchive(file, ZipArchiveMode.Create);
            using (var manifest = archive.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(manifest, document);
            using var asset = archive.CreateEntry(ImageProjectArchive.AssetName(firstKey)).Open();
            asset.WriteByte(1); // Recurso sintético com hash diferente do manifesto.
        }

        void CheckRejection(string reason, string name)
        {
            WriteFixture();
            try
            {
                ImageFiles.Load(path);
            }
            catch (InvalidDataException error)
            {
                Check(error.Message.Contains(reason, StringComparison.Ordinal), name);
                return;
            }

            Check(false, name);
        }

        CheckRejection("Vínculo de passo inválido", "broken step references are reported before reading image assets");
        document.Items[0].StepId = null;
        document.Items.Add(new ImageItem { Kind = "Image", Asset = missingKey });
        CheckRejection("Imagem do projeto ausente", "all asset entries are checked before opening the first image");
        document.Items.RemoveAt(1);
        CheckRejection("Imagem do projeto está corrompida", "asset hashes are checked once the manifest is valid");
    }

    private static void TestBitmapCache()
    {
        var encoded = ImageFiles.Png(ImageRenderer.Raster(2, 2,
            dc => dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 2, 2))));
        var cache = new ImageBitmapCache(maximumBytes: 32);
        var first = cache.Get("first", encoded);
        var second = cache.Get("second", encoded);
        Check(first.IsFrozen && ReferenceEquals(first, cache.Get("first", encoded)), "bitmap cache reuses frozen decoded images");
        cache.Get("third", encoded);
        Check(ReferenceEquals(first, cache.Get("first", encoded)) && !ReferenceEquals(second, cache.Get("second", encoded)),
            "bitmap cache evicts the least recently used image when its byte budget is reached");

        cache.RetainAssets(new Dictionary<string, byte[]> { ["second"] = encoded });
        Check(!ReferenceEquals(first, cache.Get("first", encoded)), "bitmap cache releases images removed from the document");

        var current = cache.Get("first", encoded);
        var reloadedBytes = encoded.ToArray();
        Check(!ReferenceEquals(current, cache.Get("first", reloadedBytes)), "replaced asset data invalidates a cached bitmap");

        var smallCache = new ImageBitmapCache(maximumBytes: 8);
        Check(!ReferenceEquals(smallCache.Get("large", encoded), smallCache.Get("large", encoded)),
            "an image larger than the cache budget can render without being retained");
    }

    private static void TestPngExport()
    {
        using var directory = new TemporaryImageFiles();
        var path = Path.Combine(directory.Path, "export.png");
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var workerApartment = ApartmentState.Unknown;
        var export = new ImagePngExport(() =>
        {
            workerApartment = Thread.CurrentThread.GetApartmentState();
            started.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The PNG worker was not released.");
        });

        var document = new ImageDocument { Width = 20, Height = 20, IncludeOverlay = false };
        document.Items.Add(Rect(0, 0, 20, 20, "#FF0000"));
        var pending = export.WriteAsync(path, document);
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(5)) && !pending.IsCompleted && workerApartment == ApartmentState.STA,
                "PNG export renders on a separate STA thread");
            Check(!export.WriteAsync(Path.Combine(directory.Path, "duplicate.png"), document).GetAwaiter().GetResult(),
                "one session accepts only one PNG export at a time");
            document.Width = 40;
            document.Items.Clear();
        }
        finally
        {
            release.Set();
        }

        Check(pending.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult(), "PNG export completes after publishing the file");
        var png = ImageFiles.DecodeFile(path);
        var pixels = new FormatConvertedBitmap(png, PixelFormats.Bgra32, null, 0);
        Check(png.PixelWidth == 20 && Pixel(pixels, 10, 10).SequenceEqual(new byte[] { 0, 0, 255, 255 }),
            "PNG contains the dimensions and pixels confirmed before later edits");

        var previous = File.ReadAllBytes(path);
        using var cancellation = new CancellationTokenSource();
        var canceled = false;
        try
        {
            ImageFiles.AtomicWrite(path, stream =>
            {
                stream.WriteByte(42);
                cancellation.Cancel();
            }, cancellation.Token);
        }
        catch (OperationCanceledException error) when (error.CancellationToken == cancellation.Token)
        {
            canceled = true;
        }
        Check(canceled && File.ReadAllBytes(path).SequenceEqual(previous),
            "canceling a PNG write before replacement preserves the destination");
    }

    private static void TestDrafts()
    {
        using var directory = new TemporaryImageFiles();
        var draftDirectory = Path.Combine(directory.Path, "Drafts");
        var drafts = new ImageDraftStore(draftDirectory);
        var document = new ImageDocument { Width = 20, Height = 20 };
        var draftPath = Path.Combine(draftDirectory, document.Id + ".maimage");
        var original = document.Clone();
        var saves = new List<string>();
        bool Save(ImageDocument state) => drafts.SaveAsync(state).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        ImageFiles.ProjectSaved += saves.Add;
        try
        {
            File.WriteAllText(draftDirectory, "bloqueio sintético");
            var failed = false;
            try { Save(document); }
            catch (IOException) { failed = true; }
            File.Delete(draftDirectory);
            Check(failed && Save(document) && ImageFiles.Load(draftPath).Revision == document.Revision,
                "a failed draft write can retry the same revision");
            Check(!Save(document) && saves.Count == 0,
                "a second view skips the same draft revision and draft saves publish no project event");

            document.Width = 40;
            document.Revision = Guid.NewGuid().ToString("N");
            Check(Save(document) && ImageFiles.Load(draftPath).Width == 40 &&
                  Save(original) && ImageFiles.Load(draftPath).Width == 20,
                "draft recovery follows the latest edit or undo revision");

            var projectPath = Path.Combine(directory.Path, "saved.maimage");
            ImageFiles.Save(projectPath, document);
            Check(saves.SequenceEqual(new[] { projectPath }),
                "explicit project saves still notify linked views");
        }
        finally
        {
            ImageFiles.ProjectSaved -= saves.Add;
        }
    }

    private static void TestDraftQueue()
    {
        using var directory = new TemporaryImageFiles();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var widthsWritten = new List<int>();
        var drafts = new ImageDraftStore(directory.Path, snapshot =>
        {
            widthsWritten.Add(snapshot.Width);
            if (widthsWritten.Count == 1)
            {
                started.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("The draft worker was not released.");
            }
        });
        var document = new ImageDocument { Width = 20, Height = 20 };
        var first = drafts.SaveAsync(document);
        Task<bool> latest;
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(5)) && !first.IsCompleted,
                "automatic draft writes do not wait for the disk on the caller thread");
            Check(ReferenceEquals(first, drafts.SaveAsync(document)),
                "two views share an in-flight write for the same draft revision");

            document.Width = 30;
            document.Revision = Guid.NewGuid().ToString("N");
            var intermediate = drafts.SaveAsync(document);
            document.Width = 40;
            document.Revision = Guid.NewGuid().ToString("N");
            latest = drafts.SaveAsync(document);
            Check(!intermediate.GetAwaiter().GetResult(), "a newer pending draft supersedes the intermediate revision");
        }
        finally
        {
            release.Set();
        }

        Check(first.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() &&
              latest.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() &&
              widthsWritten.SequenceEqual(new[] { 20, 40 }) &&
              ImageFiles.Load(Path.Combine(directory.Path, document.Id + ".maimage")).Revision == document.Revision,
            "draft writes keep the confirmed snapshots in order and leave the latest revision on disk");
    }

    private sealed class TemporaryImageFiles : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("maestrini-image-test-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

    private static void TestGestureCancellation(Page1Window editor)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = editor.Session;
        var selected = Rect(10, 10, 40, 30, "Red");
        session.Document.Items.Add(selected);
        session.SelectedId = selected.Id;
        session.History.Reset(session.Document);
        session.SavedRevision = session.Document.Revision;

        void BeginProvisionalEdit(Window view)
        {
            view.GetType().GetProperty("_beforeGesture", members)!.SetValue(view, session.Document.Clone());
            session.Document.Items[0].X = 70;
            session.SelectedId = null;
        }

        static void RaiseCaptureLoss(UIElement source) =>
            source.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });

        bool Restored() => !session.HasPendingGesture && !session.Dirty && !session.History.CanUndo &&
                           session.Document.Items[0].X == 10 && session.SelectedId == selected.Id;

        var surface = (Grid)typeof(Page1Window).GetProperty("Surface", members)!.GetValue(editor)!;
        BeginProvisionalEdit(editor);
        var child = new Border();
        surface.Children.Add(child);
        RaiseCaptureLoss(child);
        surface.Children.Remove(child);
        Check(session.HasPendingGesture && session.Document.Items[0].X == 70,
            "capture loss from a child control does not cancel a canvas gesture");

        RaiseCaptureLoss(surface);
        Check(Restored(), "editor canvas capture loss restores document and selection without adding undo");

        var floating = new FloatingCanvasWindow();
        try
        {
            floating.AttachSession(session);
            BeginProvisionalEdit(floating);
            var floatingSurface = (Grid)typeof(FloatingCanvasWindow).GetProperty("Surface", members)!.GetValue(floating)!;
            RaiseCaptureLoss(floatingSurface);
            Check(Restored(), "floating canvas capture loss restores the shared document without adding undo");

            BeginProvisionalEdit(floating);
            editor.SelectTool("Pen");
            Check(Restored() && session.Tool == "Pen", "tool changes cancel the other view's pending gesture");
            editor.SelectTool("Select");
        }
        finally
        {
            floating.Close();
        }
    }

    private static void TestWindow()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var window = new Page1Window();
        TestProjectSaveConflicts();
        TestLinkedProjectSaveConflict();
        TestGesturePreviewQueue(window.Dispatcher);
        TestGestureCancellation(window);
        TestGestureCompletion(window);
        TestViewChangesReusePreview(window);
        var document = new ImageDocument { Width = 900, Height = 600 };
        document.Steps.Add(new ImageStep { Code = "PASSO-01", Name = "Validar o formulário", Description = "Confira os campos destacados antes de continuar.", Color = "#0EA5E9" });
        document.Items.Add(Rect(80, 80, 500, 300, "#0EA5E9")); document.Items[0].Opacity = .12; document.Items[0].StepId = document.Steps[0].Id;
        document.Items.Add(new ImageItem { Kind = "Text", X = 100, Y = 130, Text = "Editor local\nCamadas editáveis", FontSize = 32, Color = "#14243B" });
        window.Session.Document = document;
        typeof(Page1Window).GetMethod("ResetSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        root.Resources.MergedDictionaries.Add(window.Resources);
        root.SetValue(TextElement.ForegroundProperty, Brushes.White);
        root.Measure(new Size(1400, 900)); root.Arrange(new Rect(0, 0, 1400, 900)); root.UpdateLayout();
        var image = ImageRenderer.Raster(1400, 900, dc => { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(11, 18, 32)), null, new Rect(0, 0, 1400, 900)); dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, 1400, 900)); });
        File.WriteAllBytes(Path.Combine(Output, "editor-layout.png"), ImageFiles.Png(image));
        Check(typeof(Page1Window).GetProperty("Surface", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is Grid && typeof(Page1Window).GetProperty("ItemsList", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is ListBox { Items.Count: 2 }, "window loads XAML and populated state");
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        void Invoke(string method, params object[] values) => typeof(Page1Window).GetMethod(method, fields)!.Invoke(window, values);
        ImageDocument Current() => window.Session.Document;
        typeof(Page1Window).GetField("_crop", fields)!.SetValue(window, new Rect(40, 50, 50, 50));
        Invoke("ApplyCrop");
        Check(Current().Width == 50 && Current().Height == 50 && Current().Items[0].X == 40 && Current().Items[0].Y == 30, "50 pixel crop translates editable objects");
        Check(Current().Items[0].StepId == document.Steps[0].Id, "crop preserves tracking linkage");
        var history = window.Session.History;
        Invoke("Restore", history.Undo()!);
        Check(Current().Width == 900 && Current().Items[0].X == 80, "undo crop restores document");
        ((TextBox)typeof(Page1Window).GetProperty("CanvasW", fields)!.GetValue(window)!).Text = "1000";
        ((TextBox)typeof(Page1Window).GetProperty("CanvasH", fields)!.GetValue(window)!).Text = "700";
        Invoke("ResizeCanvas");
        Check(Current().Width == 1000 && Current().Items[0].Width == 500 && Current().Items[0].X == 80, "canvas enlargement does not scale layers");
        window.Session.SavedRevision = Current().Revision;
        window.Close(); app.Shutdown();
    }

    private static void TestProjectSaveConflicts()
    {
        using var directory = new TemporaryImageFiles();
        var path = Path.Combine(directory.Path, "project.maimage");
        ImageFiles.Save(path, new ImageDocument { Width = 220, Height = 140 });
        var editor = new Page1Window();
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var load = typeof(Page1Window).GetMethod("LoadProject", members)!;
        var save = typeof(Page1Window).GetMethod("SaveProject", members)!;

        try
        {
            load.Invoke(editor, [path, false]);
            editor.Session.Document.Width = 240;
            editor.Session.Commit();
            Check(save.Invoke(editor, [false]) is true && !editor.Session.Dirty && ImageFiles.Load(path).Width == 240,
                "normal project save publishes the edit and marks it saved");

            editor.Session.Document.Width = 260;
            editor.Session.Commit();
            Check(save.Invoke(editor, [false]) is true && ImageFiles.Load(path).Width == 260,
                "a second save uses the project version published by the first save");

            var external = ImageFiles.Load(path);
            external.Width = 280;
            ImageFiles.Save(path, external);
            var externalBytes = File.ReadAllBytes(path);
            editor.Session.Document.Width = 300;
            editor.Session.Commit();

            var conflict = false;
            try { save.Invoke(editor, [false]); }
            catch (TargetInvocationException error) when (error.InnerException is IOException io &&
                io.Message.Contains("Salvar como", StringComparison.Ordinal)) { conflict = true; }
            Check(conflict && File.ReadAllBytes(path).SequenceEqual(externalBytes)
                  && editor.Session.Dirty && editor.Session.Document.Width == 300,
                "an external change with the same embedded revision preserves the file and keeps the local edit unsaved");

            var copy = Path.Combine(directory.Path, "copy.maimage");
            editor.Session.SaveProject(copy, replaceSelectedDestination: true);
            Check(ImageFiles.Load(copy).Width == 300 && File.ReadAllBytes(path).SequenceEqual(externalBytes) && !editor.Session.Dirty,
                "saving a copy after a conflict preserves both the local edit and the external original");
        }
        finally
        {
            editor.Session.SavedRevision = editor.Session.Document.Revision;
            editor.Close();
        }
    }

    private static void TestLinkedProjectSaveConflict()
    {
        using var directory = new TemporaryImageFiles();
        using var note = TaskNoteSession.CreateNew(new TaskNoteStore(directory.Path), "Projeto vinculado");
        var path = Path.Combine(directory.Path, "linked.maimage");
        ImageFiles.Save(path, new ImageDocument { Width = 220, Height = 140 });
        var link = TaskNoteImageBridge.LinkExistingImageFile(note, path);
        var (document, fileRevision) = ImageFiles.LoadWithRevision(path);
        var session = new ImageEditorSession { Document = document, SavedRevision = document.Revision };
        session.SetProjectFile(path, fileRevision);
        using var binding = new TaskNoteImageBridge.TaskNoteImageBinding(note, session, link.Id, path);

        session.Document.Width = 240;
        session.Commit();
        session.NotifyChanged(session);
        Check(ImageFiles.Load(path).Width == 240 && note.Document.Images.Single().Width == 240 && !session.Dirty,
            "linked synchronization publishes the project before updating the note");

        var external = ImageFiles.Load(path);
        external.Width = 260;
        ImageFiles.Save(path, external);
        var externalBytes = File.ReadAllBytes(path);
        session.Document.Width = 280;
        session.Commit();
        session.NotifyChanged(session);
        Check(File.ReadAllBytes(path).SequenceEqual(externalBytes) && note.Document.Images.Single().Width == 240
              && session.Dirty && session.Document.Width == 280 && session.LinkedSyncWarning?.Contains("Salvar como") == true,
            "linked synchronization respects a revision conflict without publishing the image or note changes");
    }

    private static void TestGesturePreviewQueue(Dispatcher dispatcher)
    {
        var frames = new List<bool>();
        using var preview = new ImagePreviewQueue(dispatcher, frames.Add, TimeSpan.Zero);
        void ProcessFrame() => dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        for (int i = 0; i < 100; i++)
            preview.Request(redrawContent: i == 0);
        Check(frames.Count == 0, "mouse moves schedule the preview without painting immediately");
        ProcessFrame();
        Check(frames.SequenceEqual(new[] { true }), "a burst paints once and includes the requested image render");

        preview.Request(redrawContent: true);
        preview.Cancel();
        ProcessFrame();
        Check(frames.Count == 1, "final refresh cancels the pending gesture preview");

        preview.Request(redrawContent: false);
        ProcessFrame();
        Check(frames.SequenceEqual(new[] { true, false }), "crop previews can refresh adorners alone");

        preview.Request(redrawContent: true);
        preview.Dispose();
        preview.Request(redrawContent: true);
        ProcessFrame();
        Check(frames.Count == 2, "closing the preview queue cancels the pending draw");
    }

    private static void TestGestureCompletion(Page1Window editor)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = editor.Session;
        var item = session.Document.Items.Single();
        var start = new Point(20, 20);

        void BeginMove(Window view)
        {
            var type = view.GetType();
            type.GetProperty("_beforeGesture", members)!.SetValue(view, session.Document.Clone());
            type.GetField("_gesture", members)!.SetValue(view, "move");
            type.GetField("_start", members)!.SetValue(view, start);
            type.GetField("_original", members)!.SetValue(view, item.Clone());
        }

        BeginMove(editor);
        item.X = 90; // The last preview was elsewhere before the pointer returned to the origin.
        editor.FinishGesture(start, snapRotation: false);
        Check(item.X == 10 && !session.History.CanUndo && !session.Dirty && !session.HasPendingGesture,
            "releasing at the drag origin restores the item and skips undo history");

        var floating = new FloatingCanvasWindow();
        try
        {
            floating.AttachSession(session);
            BeginMove(floating);
            item.X = 15;
            floating.FinishGesture(new Point(65, 20), snapRotation: false);
            Check(item.X == 55 && session.Dirty && !session.HasPendingGesture,
                "floating canvas uses the release position even when the last preview was elsewhere");

            var restored = session.History.Undo();
            Check(restored?.Items.Single().X == 10 && !session.History.CanUndo && session.History.CanRedo,
                "a completed drag adds exactly one undo entry");
            session.Document = restored!;
        }
        finally
        {
            session.SavedRevision = session.Document.Revision;
            floating.Close();
        }

        var original = Rect(10, 10, 40, 30, "Red");
        var rotating = original.Clone();
        var center = ImageGeometry.Center(original);
        ImageGeometry.ApplyItemGesture(rotating, original, "rotate", 8,
            center + new Vector(30, 0), center + new Vector(30, 1), snapRotation: true);
        Check(!ImageGeometry.FinishTransform(rotating, original), "rotation that snaps to the same angle creates no change");

        var stroke = new ImageItem { Kind = "Pen", Points = [new(10, 10)] };
        ImageGeometry.ApplyItemGesture(stroke, null, "draw", 0, new Point(10, 10), new Point(25, 20), snapRotation: false);
        Check(ImageGeometry.IsCompletedDrawing(stroke) && stroke.Points[^1] == new ImagePoint(25, 20),
            "the mouse release position contributes the last point to a freehand stroke");
    }
    private static void TestViewChangesReusePreview(Page1Window editor)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        static System.Windows.Controls.Image Preview(Window window) =>
            (System.Windows.Controls.Image)window.GetType().GetProperty("PreviewImage", members)!.GetValue(window)!;
        static ScaleTransform Zoom(Window window) =>
            (ScaleTransform)window.GetType().GetProperty("ZoomTransform", members)!.GetValue(window)!;

        var floating = new FloatingCanvasWindow();
        var session = editor.Session;
        try
        {
            floating.AttachSession(session);
            var editorPreview = Preview(editor).Source;
            var floatingPreview = Preview(floating).Source;
            var oldZoom = Zoom(editor).ScaleX;
            editor.ExecuteAction("zoomIn");
            Check(Zoom(editor).ScaleX > oldZoom && ReferenceEquals(editorPreview, Preview(editor).Source) &&
                  ReferenceEquals(floatingPreview, Preview(floating).Source),
                "zoom scales the canvas while both views retain their preview bitmaps");

            editor.SelectTool("Pen");
            var floatingSurface = (Grid)typeof(FloatingCanvasWindow).GetProperty("Surface", members)!.GetValue(floating)!;
            Check(floatingSurface.Cursor == Cursors.Cross && ReferenceEquals(editorPreview, Preview(editor).Source) &&
                  ReferenceEquals(floatingPreview, Preview(floating).Source),
                "tool changes update the linked view without rendering either bitmap again");

            session.Document.Width++;
            session.Commit();
            session.NotifyChanged(new object());
            Check(!ReferenceEquals(editorPreview, Preview(editor).Source) &&
                  !ReferenceEquals(floatingPreview, Preview(floating).Source),
                "document changes still render both views");
            editor.SelectTool("Select");
        }
        finally
        {
            session.SavedRevision = session.Document.Revision;
            floating.Close();
        }
    }
}
