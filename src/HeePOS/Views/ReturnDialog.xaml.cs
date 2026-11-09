using System.Collections.ObjectModel;
using System.Windows;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public partial class ReturnDialog : Window
{
    private readonly Sale _sale;

    public ReturnDialog(Sale sale)
    {
        InitializeComponent();
        _sale = sale;
        DataContext = this;
        HeaderText.Text = $"{sale.Number} • {sale.CreatedAt:dd/MM/yyyy HH:mm} • Total {Money.Format(sale.Total)}";

        foreach (var item in sale.Items.Where(i => i.ReturnableQty > 0))
        {
            var row = new ReturnRow(item, sale);
            row.PropertyChanged += (_, _) => UpdateTotal();
            Rows.Add(row);
        }

        UpdateTotal();
    }

    public ObservableCollection<ReturnRow> Rows { get; } = new();
    public Dictionary<long, long> SelectedQuantities { get; } = new();
    public bool Restock => RestockCheck.IsChecked == true;
    public string Note => NoteBox.Text.Trim();

    private void UpdateTotal()
    {
        TotalText.Text = Money.Format(Math.Min(Rows.Sum(r => r.Amount),
            Math.Max(0, _sale.Total - _sale.Items.Sum(i => i.RefundedAmount))));
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        SelectedQuantities.Clear();
        foreach (var row in Rows)
        {
            if (row.QtyText.Trim().Length == 0) continue;

            if (!long.TryParse(row.QtyText.Trim(), out var qty) || qty < 0)
            {
                ErrorText.Text = $"Jumlah retur \"{row.Name}\" tidak valid.";
                return;
            }

            if (qty > row.Returnable)
            {
                ErrorText.Text = $"Jumlah retur \"{row.Name}\" melebihi sisa yang bisa diretur ({row.Returnable}).";
                return;
            }

            if (qty > 0) SelectedQuantities[row.Item.Id] = qty;
        }

        if (SelectedQuantities.Count == 0)
        {
            ErrorText.Text = "Isi minimal satu jumlah retur.";
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
