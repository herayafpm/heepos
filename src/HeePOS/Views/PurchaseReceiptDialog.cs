using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public sealed class PurchaseReceiptDialog : Window
{
    private readonly List<(PurchaseOrderItem Item, TextBox Qty, TextBox Expiry)> _rows = new();

    public PurchaseReceiptDialog(PurchaseOrder order, PurchaseOrderRepository orders)
    {
        Title = $"Terima PO {order.Number}";
        Width = 780; Height = 570; MinWidth = 650; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new DockPanel { Margin = new Thickness(22) };
        Content = root;
        var help = new TextBlock { Text = "Isi qty sesuai satuan PO. Qty 0 dilewati. Penerimaan membuat tagihan pemasok; catat pelunasan melalui Utang & Retur Pemasok. Kedaluwarsa: yyyy-MM-dd; kosongkan bila belum diketahui.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(help, Dock.Top); root.Children.Add(help);
        var invoiceFields = new StackPanel { Margin = new Thickness(0,0,0,12) };
        invoiceFields.Children.Add(new TextBlock { Text="Nomor faktur pemasok (opsional, unik per pemasok/penerimaan)" });
        var invoiceRef = new HintBox { Hint = "Nomor faktur dari pemasok (opsional)", MaxLength=100 }; invoiceFields.Children.Add(invoiceRef);
        invoiceFields.Children.Add(new TextBlock { Text="Jatuh tempo tagihan" });
        var due = new DatePicker { SelectedDate=DateTime.Today }; invoiceFields.Children.Add(due);
        DockPanel.SetDock(invoiceFields,Dock.Top); root.Children.Add(invoiceFields);
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.Firebrick };
        footer.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(buttons);
        var cancel = new Button { Content = "Batal", IsCancel = true, Margin = new Thickness(6) };
        var save = new Button { Content = "Simpan Penerimaan", Margin = new Thickness(6) };
        buttons.Children.Add(cancel); buttons.Children.Add(save);
        var rows = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        foreach (var item in order.Items.Where(i => i.RemainingQty > 0))
        {
            var panel = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            panel.ColumnDefinitions.Add(new ColumnDefinition());
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            panel.Children.Add(new TextBlock { Text = $"{item.Name} · {item.Barcode}\nSisa: {item.RemainingQty:N0} {item.UnitName} (isi {item.UnitFactor:N0})",
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var qty = new HintBox { Hint = "Qty", Text = "0", Margin = new Thickness(6), ToolTip = "Qty diterima" };
            Grid.SetColumn(qty, 1); panel.Children.Add(qty);
            var expiry = new HintBox { Hint = "yyyy-MM-dd", Margin = new Thickness(6), ToolTip = "Kedaluwarsa yyyy-MM-dd (opsional)" };
            Grid.SetColumn(expiry, 2); panel.Children.Add(expiry);
            _rows.Add((item, qty, expiry)); rows.Children.Add(panel);
        }
        save.Click += (_, _) =>
        {
            try
            {
                var receipt = new List<PurchaseReceiptLine>();
                foreach (var row in _rows)
                {
                    if (!Money.TryParse(row.Qty.Text, out var qty) || qty < 0)
                        throw new InvalidOperationException($"Qty {row.Item.Name} harus bilangan bulat nol atau lebih.");
                    if (qty == 0) continue;
                    if (qty > row.Item.RemainingQty)
                        throw new InvalidOperationException($"Qty {row.Item.Name} melebihi sisa pesanan.");
                    DateTime? expiry = null;
                    if (!string.IsNullOrWhiteSpace(row.Expiry.Text))
                    {
                        if (!DateTime.TryParseExact(row.Expiry.Text.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                            throw new InvalidOperationException($"Tanggal kedaluwarsa {row.Item.Name} tidak valid.");
                        expiry = date.Date;
                    }
                    receipt.Add(new PurchaseReceiptLine(row.Item.Id, qty, expiry));
                }
                if (receipt.Count == 0) throw new InvalidOperationException("Isi minimal satu qty penerimaan.");
                if (AppMessageBox.Show(this, "Simpan penerimaan dan tambahkan stok sesuai qty yang diisi?", "Terima PO",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                orders.Receive(order.Id, receipt, invoiceRef.Text, due.SelectedDate ?? throw new InvalidOperationException("Isi jatuh tempo."));
                DialogResult = true;
            }
            catch (Exception ex)
            {
                AppLog.Error("po.receive", $"Gagal menyimpan penerimaan {order.Number}", ex);
                error.Text = ex.Message;
            }
        };
    }
}
