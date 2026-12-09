using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Animation;
using Maestrini.Setup.ViewModels;

namespace Maestrini.Setup;

public partial class MainWindow : Window
{
    private readonly MainSetupViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainSetupViewModel();
        DataContext = _viewModel;

        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainSetupViewModel.CurrentStep))
                PlayStageTransition();
        };
    }

    private void PlayStageTransition()
    {
        if (!SystemParameters.ClientAreaAnimation)
            return;

        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180));
        var slide = new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        StageContainer.BeginAnimation(OpacityProperty, fade);
        StageSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsInstalling)
        {
            e.Cancel = true;
            MessageBox.Show(
                this,
                "Calma lá! O Panda tá no meio do solo gravando os arquivos no disco — fechar agora vai derrubar o amplificador!",
                "Maestrini Dev — Segura esse Cabo!",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}

