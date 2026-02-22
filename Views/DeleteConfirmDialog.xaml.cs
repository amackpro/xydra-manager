using System.Windows;

namespace Xydra.Views;

public partial class DeleteConfirmDialog : Window
{
    public bool DeleteFile => DeleteFileRadio.IsChecked == true;
    
    public DeleteConfirmDialog(string fileName)
    {
        InitializeComponent();
        FileNameText.Text = fileName;
    }
    
    private void YesButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
    
    private void NoButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
