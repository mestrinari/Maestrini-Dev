using System.Windows;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Windows;

public partial class PetTaskConfirmationWindow : Window
{
    internal PetTaskConfirmationWindow(PetTaskProposal proposal)
    {
        InitializeComponent();
        Summary.Text = proposal.Preview;
        Notes.Text = proposal.NotesPreview;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
