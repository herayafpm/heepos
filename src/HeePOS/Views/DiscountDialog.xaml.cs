using System.Windows;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class DiscountDialog : Window
{
    public DiscountDialog(string title, string subject)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        SubjectText.Text = subject;
        Loaded += (_, _) => ValueBox.Focus();
    }

    public DiscountInput? Result { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var text = ValueBox.Text.Trim();
        var isPercent = PercentRadio.IsChecked == true;

        if (isPercent)
        {
            if (!decimal.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var percent) || percent <= 0)
            {
                ErrorText.Text = "Masukkan persentase lebih dari nol.";
                return;
            }

            if (percent > 100)
            {
                ErrorText.Text = "Persentase maksimal 100%.";
                return;
            }

            Result = new DiscountInput
            {
                IsPercent = true,
                Value = (long)Math.Round(percent, MidpointRounding.AwayFromZero)
            };
        }
        else
        {
            if (!Money.TryParse(text, out var amount) || amount <= 0)
            {
                ErrorText.Text = "Masukkan nominal lebih dari nol.";
                return;
            }

            Result = new DiscountInput
            {
                IsPercent = false,
                Value = amount
            };
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
