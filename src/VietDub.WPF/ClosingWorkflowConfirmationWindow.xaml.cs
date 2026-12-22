using System.Windows;
using System.Windows.Input;
using VietDub.Core.Models;

namespace VietDub.WPF
{
    public partial class ClosingWorkflowConfirmationWindow : Window
    {
        public CloseActionChoice Choice { get; private set; } = CloseActionChoice.Cancel;

        public ClosingWorkflowConfirmationWindow(string statusInfo)
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(statusInfo))
            {
                TxtProgressMessage.Text = statusInfo;
            }
        }

        private void OptionSaveAndExit_Click(object sender, MouseButtonEventArgs e)
        {
            Choice = CloseActionChoice.SaveAndExit;
            DialogResult = true;
            Close();
        }

        private void OptionRunInBackground_Click(object sender, MouseButtonEventArgs e)
        {
            Choice = CloseActionChoice.RunInBackground;
            DialogResult = true;
            Close();
        }

        private void OptionDiscardAndExit_Click(object sender, MouseButtonEventArgs e)
        {
            Choice = CloseActionChoice.DiscardAndExit;
            DialogResult = true;
            Close();
        }

        private void BtnCancelClose_Click(object sender, RoutedEventArgs e)
        {
            Choice = CloseActionChoice.Cancel;
            DialogResult = false;
            Close();
        }
    }
}
