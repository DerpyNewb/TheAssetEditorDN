using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Editors.AnimIdMigrator
{
    public partial class AnimIdMigratorView : UserControl
    {
        public AnimIdMigratorView()
        {
            InitializeComponent();
        }

        void FromFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Slot tables (*.csv;*.txt)|*.csv;*.txt|All files (*.*)|*.*" };
            if (dialog.ShowDialog() == true && DataContext is AnimIdMigratorViewModel viewModel)
                viewModel.LoadTableFromFile(dialog.FileName);
        }
    }
}
