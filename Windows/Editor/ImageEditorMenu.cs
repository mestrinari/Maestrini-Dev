using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

internal static class ImageEditorMenu
{
    public static void Attach(Window window, IImageEditorHost host)
    {
        window.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
            var menu = new ContextMenu { PlacementTarget = window, Placement = PlacementMode.MousePoint };
            void Add(string title, Action action)
            {
                var item = new MenuItem { Header = title };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source is not TextBoxBase)
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            if (source is TextBoxBase text)
            {
                Add("Recortar texto", () => ApplicationCommands.Cut.Execute(null, text));
                Add("Copiar texto", () => ApplicationCommands.Copy.Execute(null, text));
                Add("Colar texto", () => ApplicationCommands.Paste.Execute(null, text));
                menu.Items.Add(new Separator());
            }
            Add("Desfazer", () => host.ExecuteAction("undo"));
            Add("Refazer", () => host.ExecuteAction("redo"));
            menu.Items.Add(new Separator());
            foreach (var (label, tool) in new[] { ("Selecionar", "Select"), ("Lápis", "Pen"), ("Borracha", "Eraser"), ("Retângulo", "Rectangle"), ("Linha", "Line"), ("Círculo", "Circle"), ("Triângulo", "Triangle"), ("Texto", "Text"), ("Recortar imagem", "Crop") })
                Add(label, () => host.SelectTool(tool));
            menu.Items.Add(new Separator());
            Add("Adicionar imagem…", () => host.ExecuteAction("import"));
            Add("Copiar imagem completa", () => host.ExecuteAction("copyImage"));
            Add("Excluir camadas não fixas", () => host.ExecuteAction("deleteUnlocked"));
            Add("Colar imagem", () => host.ExecuteAction("paste"));
            var capture = new MenuItem { Header = "Capturar tela…" };
            capture.Click += async (_, _) =>
            {
                try { await host.TriggerCapture(); }
                catch (Exception error) { MessageBox.Show(window, error.Message, "Captura", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            menu.Items.Add(capture);
            Add("Salvar projeto", () => host.ExecuteAction("save"));
            Add("Salvar projeto como…", () => host.ExecuteAction("saveAs"));
            Add("Exportar PNG…", () => host.ExecuteAction("export"));
            menu.Items.Add(new Separator());
            Add("Trazer camada para frente", () => host.ExecuteAction("front"));
            Add("Enviar camada para trás", () => host.ExecuteAction("back"));
            Add("Bloquear / desbloquear camada", host.ToggleLockSelected);
            Add("Excluir camada", () => host.ExecuteAction("delete"));
            Add("Ajustar imagem à área", () => host.ExecuteAction("fit"));
            Add("Alternar janela compacta", () => WindowPip.SetActive(window, !WindowPip.IsActive(window)));
            Add("Fixar / soltar no topo", () => window.Topmost = !window.Topmost);
            e.Handled = true;
            menu.IsOpen = true;
        };
    }
}
