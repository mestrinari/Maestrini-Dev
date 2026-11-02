using System.Windows;
namespace MaestriniDev.Windows;
public partial class ConsoleWindow : Window
{
 public ConsoleWindow() { InitializeComponent(); }
 private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
