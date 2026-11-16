using System.Windows;

namespace MaestriniDev.Windows;

public partial class Page1Window : Window
{
    public Page1Window() => InitializeComponent();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
