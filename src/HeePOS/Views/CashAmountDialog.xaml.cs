using System.Windows;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class CashAmountDialog : Window
{
    public CashAmountDialog(string title, string description, string saveLabel, long initialAmount)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        DescriptionText.Text = description;
        SaveButton.Content = saveLabel;
        if (initialAmount > 0) AmountBox.Text = initialAmount.ToString("N0");
        Loaded += (_, _) => AmountBox.Focus();
    }

    public long Amount { get; private set; }
    public string Note { get; private set; } = "";

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!Money.TryParse(AmountBox.Text, out var amount) || amount < 0)
        {
            ErrorText.Text = "Jumlah tidak valid.";
            ErrorPanel.Visibility = Visibility.Visible;
            return;
        }

        Amount = amount;
        Note = NoteBox.Text.Trim();
        DialogResult = true;
    }
}
