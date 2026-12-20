using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>암호 PDF 의 비밀번호를 받는다. 맞을 때까지 닫히지 않고, 취소하면 Result 가 null 이다.</summary>
public partial class PasswordDialog : Window
{
    private readonly Func<string, Task<PdfDocument>> _tryOpen;

    public PdfDocument? Result { get; private set; }

    /// <param name="tryOpen">비밀번호로 문서를 연다. 틀리면 <see cref="PdfPasswordException"/> 을 던진다.</param>
    public PasswordDialog(string fileName, Func<string, Task<PdfDocument>> tryOpen)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        _tryOpen = tryOpen;
        Message.Text = $"'{fileName}' 은(는) 암호가 걸린 문서입니다.\n암호를 입력해 주세요.";
        Loaded += (_, _) => Box.Focus();
    }

    private void Box_PasswordChanged(object sender, RoutedEventArgs e) => ErrorText.Visibility = Visibility.Collapsed;

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        OkButton.IsEnabled = false;
        try
        {
            Result = await _tryOpen(Box.Password);
            DialogResult = true;
        }
        catch (PdfPasswordException)
        {
            ErrorText.Text = "암호가 맞지 않습니다";
            ErrorText.Visibility = Visibility.Visible;
            Box.Focus();
            Box.SelectAll();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"파일을 열 수 없습니다. {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
        finally { OkButton.IsEnabled = true; }
    }
}
