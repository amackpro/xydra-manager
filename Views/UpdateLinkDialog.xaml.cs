using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace Xydra.Views;

public partial class UpdateLinkDialog : Window
{
    public string NewUrl => UrlTextBox.Text.Trim();
    
    public UpdateLinkDialog(string currentUrl)
    {
        InitializeComponent();
        UrlTextBox.Text = currentUrl;
        UrlTextBox.SelectAll();
        UrlTextBox.Focus();
    }
    
    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(UrlTextBox.Text))
        {
            MessageBox.Show("Please enter a valid URL.", "Invalid URL", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        
        if (!Uri.TryCreate(UrlTextBox.Text.Trim(), UriKind.Absolute, out var uri) || 
            (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            MessageBox.Show("Please enter a valid HTTP or HTTPS URL.", "Invalid URL", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        
        DialogResult = true;
        Close();
    }
    
    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
