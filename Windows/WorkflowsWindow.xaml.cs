using System.Windows;
namespace MaestriniDev.Windows;
public partial class WorkflowsWindow : Window
{
 public WorkflowsWindow() { InitializeComponent(); }
 private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
