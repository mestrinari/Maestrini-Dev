using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Apresentacao.Modulos.Olho;
using MaestriniDev.Windows;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Check(typeof(MediaCapture).FullName == "Windows.Media.Capture.MediaCapture" &&
                  typeof(MediaFrameReader).FullName == "Windows.Media.Capture.Frames.MediaFrameReader",
                "A projeção WinRT da captura e do leitor está disponível");

            var panda = new PetWindow();
            var raiz = (FrameworkElement)panda.FindName("RootGrid");
            var ferramentas = raiz.ContextMenu.Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "⚡ Ferramentas Rápidas"));
            var acao = ferramentas.Items.OfType<MenuItem>()
                .Single(item => AutomationProperties.GetAutomationId(item) == "controle-por-mao");
            Check(Equals(acao.Header, "Controle por mão"), "Controle por mão está nas Ferramentas Rápidas do Panda");

            Clicar(acao);
            var primeira = app.Windows.OfType<JanelaOlho>().Single();
            try
            {
                Check(primeira.IsVisible && primeira.Owner is null, "O menu abre a janela independente do Olho");
                VerificarEstadoInicial(primeira);

                Clicar(acao);
                Check(ReferenceEquals(app.Windows.OfType<JanelaOlho>().Single(), primeira),
                    "Dois acionamentos do menu usam a mesma janela");

                primeira.WindowState = WindowState.Minimized;
                Clicar(acao);
                Check(ReferenceEquals(app.Windows.OfType<JanelaOlho>().Single(), primeira) &&
                      primeira.WindowState == WindowState.Normal,
                    "O menu restaura a mesma janela minimizada");

                VerificarAnimacao(panda);
            }
            finally
            {
                primeira.Close();
            }

            Check(!app.Windows.OfType<JanelaOlho>().Any(), "Fechar remove a instância anterior");
            Clicar(acao);
            var reaberta = app.Windows.OfType<JanelaOlho>().Single();
            try
            {
                Check(reaberta.IsVisible && !ReferenceEquals(primeira, reaberta), "O menu reabre uma nova janela");
                VerificarEstadoInicial(reaberta);
            }
            finally
            {
                reaberta.Close();
            }

            return 0;
        }
        catch (Exception erro)
        {
            Console.Error.WriteLine(erro);
            return 1;
        }
    }

    private static void Clicar(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static void VerificarAnimacao(PetWindow panda)
    {
        panda.Show();
        var imagem = (Image)panda.FindName("PetImage");
        var quadro = imagem.Source;
        var espera = new DispatcherFrame();
        var prazo = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        prazo.Tick += (_, _) => espera.Continue = false;
        var propriedade = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        EventHandler mudouQuadro = (_, _) => espera.Continue = false;
        propriedade.AddValueChanged(imagem, mudouQuadro);
        try
        {
            prazo.Start();
            Dispatcher.PushFrame(espera);
            Check(quadro is not null && imagem.Source is not null && !ReferenceEquals(quadro, imagem.Source),
                "O mascote avança a animação enquanto a janela do Olho está aberta");
        }
        finally
        {
            prazo.Stop();
            propriedade.RemoveValueChanged(imagem, mudouQuadro);
            // O processo de teste descarta a janela sem acionar a gravação das preferências do mascote.
            panda.Hide();
        }
    }

    private static void VerificarEstadoInicial(JanelaOlho janela)
    {
        Check(janela.FindName("EstadoCamera") is TextBlock { Text: "Câmera parada" } &&
              janela.FindName("IniciarCamera") is Button { IsEnabled: false }, "A janela inicia com a câmera parada");
        Check(janela.FindName("EstadoCursor") is TextBlock { Text: "Cursor desativado" },
            "A janela inicia com o cursor desativado");
    }

    private static void Check(bool condicao, string caso)
    {
        if (!condicao)
            throw new InvalidOperationException($"FAIL: {caso}");

        Console.WriteLine($"PASS: {caso}");
    }
}
