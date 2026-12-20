using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace HeePOS.Views;

public sealed class SupplierFinanceWindow : Window
{
    private readonly SupplierFinanceRepository _repo = new();
    private readonly DialogService _dialogs;
    private readonly TextBox _search = new() { Width=300, ToolTip="Pemasok, nomor faktur, atau PO" };
    private readonly CheckBox _unpaid = new() { Content="Utang / refund terbuka", IsChecked=true, Margin=new Thickness(12,0,12,0), VerticalAlignment=VerticalAlignment.Center };
    private readonly DataGrid _grid = new() { AutoGenerateColumns=false, IsReadOnly=true, CanUserAddRows=false, SelectionMode=DataGridSelectionMode.Single };
    private readonly TextBlock _status = new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,0) };
    private readonly Button _previous = new() { Content="Sebelumnya" }, _next = new() { Content="Berikutnya" };
    private int _page;
    public SupplierFinanceWindow(DialogService dialogs)
    {
        _dialogs=dialogs; Title="Utang & Retur Pemasok"; Width=1150; Height=700; MinWidth=680; MinHeight=420;
        Background=Brushes.White; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel { Margin=new Thickness(20) }; Content=root;
        var top=new StackPanel(); DockPanel.SetDock(top,Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text="UTANG & RETUR PEMASOK",FontSize=20,FontWeight=FontWeights.Bold });
        top.Children.Add(new TextBlock { Text="Tagihan otomatis berasal dari barang yang diterima. Saldo utang lama dicatat manual tanpa menambah stok. Pembayaran tunai memakai kas shift aktif.", TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,12) });
        Infrastructure.Placeholder.SetText(_search,"Pemasok, nomor faktur, atau PO");
        var filters=new WrapPanel { Margin=new Thickness(0,0,0,12) }; filters.Children.Add(_search); filters.Children.Add(_unpaid); top.Children.Add(filters);
        AddButton(filters,"Cari / muat ulang",()=> { _page=0; Load(); });
        AddButton(filters,"Saldo awal / faktur lain",()=> { if(!_dialogs.RequireManager())return; OpeningInvoice(); Load(); });
        var bottom=new StackPanel(); DockPanel.SetDock(bottom,Dock.Bottom); root.Children.Add(bottom);
        var actions=new WrapPanel { Margin=new Thickness(0,12,0,0) }; bottom.Children.Add(actions);
        AddButton(actions,"Bayar / cicil",()=> { if(!_dialogs.RequireManager())return; Pay(Selected()); Load(); });
        AddButton(actions,"Terima refund",()=> { if(!_dialogs.RequireManager())return; ReceiveRefund(Selected()); Load(); });
        AddButton(actions,"Retur barang",()=> { if(!_dialogs.RequireManager())return; Return(Selected()); Load(); });
        AddButton(actions,"Rincian / cetak",()=> { var invoice=Selected(); var text=_repo.GetStatement(invoice.Id); new TextReportWindow("Rincian pemasok · "+invoice.Number,text,()=>_dialogs.PrintReport("Rincian pemasok",text)){Owner=this}.ShowDialog(); });
        AddButton(actions,"Ringkasan utang / refund",()=> { var text=_repo.GetDebtSummary(); new TextReportWindow("Posisi utang pemasok",text,()=>_dialogs.PrintReport("Posisi utang pemasok",text)){Owner=this}.ShowDialog(); });
        actions.Children.Add(_previous); actions.Children.Add(_next);
        _previous.Click+=(_,_)=>Guard(()=>{_page--;Load();}); _next.Click+=(_,_)=>Guard(()=>{_page++;Load();});
        bottom.Children.Add(_status);
        foreach(var column in new[] { ("Nomor","Number",175), ("Pemasok","SupplierName",160), ("Faktur pemasok","SupplierReference",145), ("Jatuh tempo","DueDate",105), ("Tagihan","Total",120), ("Retur","Returned",110), ("Dibayar","Paid",110), ("Refund diterima","Refunded",110), ("Menunggu refund","PendingRefund",130), ("Sisa utang","Balance",120), ("Status","StatusLabel",150) })
            _grid.Columns.Add(new DataGridTextColumn { Header=column.Item1, Width=column.Item3, Binding=new Binding(column.Item2){StringFormat=column.Item2=="DueDate"?"dd/MM/yyyy":column.Item2 is "Total" or "Returned" or "Paid" or "Refunded" or "PendingRefund" or "Balance"?"N0":null} });
        _grid.SetResourceReference(StyleProperty,"AppDataGrid"); root.Children.Add(_grid);
        _unpaid.Checked+=(_,_)=>Guard(()=>{_page=0;Load();}); _unpaid.Unchecked+=(_,_)=>Guard(()=>{_page=0;Load();});
        Guard(Load);
    }
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            AppLog.Error("supplier-finance", Title, ex);
            AppMessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private void AddButton(Panel panel,string label,Action action)
    {
        var button=new Button {Content=label,Margin=new Thickness(0,0,8,6)}; button.Click+=(_,_)=>Guard(action); panel.Children.Add(button);
    }
    private SupplierInvoice Selected()=>_grid.SelectedItem as SupplierInvoice ?? throw new InvalidOperationException("Pilih tagihan terlebih dahulu.");
    private void Load()
    {
        var id=(_grid.SelectedItem as SupplierInvoice)?.Id;
        var rows=_repo.GetInvoices(_search.Text,_unpaid.IsChecked==true,_page*100);
        _grid.ItemsSource=rows.Take(100).ToList(); _grid.SelectedItem=rows.FirstOrDefault(i=>i.Id==id);
        _previous.IsEnabled=_page>0; _next.IsEnabled=rows.Count>100;
        _status.Text=$"Halaman {_page+1} · {Math.Min(rows.Count,100)} tagihan. Pilih tagihan untuk melihat rincian pembayaran, retur, dan refund.";
    }
    private void OpeningInvoice()
    {
        var dialog=new TradingDialog("Saldo awal / faktur lain",620,650){Owner=this};
        dialog.Hint("Masukkan sisa utang yang belum dicatat. Tidak menambah stok. Jangan mencatat ulang tagihan yang sudah dibuat otomatis saat penerimaan PO.");
        var suppliers=new SupplierRepository().GetAll();
        var supplier=dialog.Field("Pemasok",new ComboBox {ItemsSource=suppliers,DisplayMemberPath="Name",SelectedIndex=0});
        var reference=dialog.Field("Nomor faktur pemasok (wajib, unik)",new HintBox { Hint = "Nomor faktur dari pemasok",MaxLength=100});
        var date=dialog.Field("Tanggal faktur",new DatePicker {SelectedDate=DateTime.Today});
        var due=dialog.Field("Jatuh tempo",new DatePicker {SelectedDate=DateTime.Today});
        var amount=dialog.Field("Sisa utang (Rp)",MoneyInput.Enable(new HintBox { Hint = "Contoh: 1500000" }));
        var note=dialog.Field("Keterangan saldo awal / faktur lain (wajib)",new HintBox { Hint = "Contoh: Saldo utang sebelum memakai HeePOS",MaxLength=1000});
        dialog.Action("Batal",()=>dialog.DialogResult=false);
        dialog.Action("Simpan tagihan",()=>{
            if(supplier.SelectedItem is not Supplier s || !Money.TryParse(amount.Text,out var value))throw new InvalidOperationException("Pilih pemasok dan isi nominal utang.");
            if(AppMessageBox.Show(dialog,"Catat saldo utang ini tanpa menambah stok?","Simpan tagihan",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            _repo.AddOpeningInvoice(s.Id,reference.Text,date.SelectedDate??throw new InvalidOperationException("Isi tanggal faktur."),due.SelectedDate??throw new InvalidOperationException("Isi jatuh tempo."),value,note.Text); dialog.DialogResult=true;
        }); dialog.ShowDialog();
    }
    private void Pay(SupplierInvoice selected)
    {
        var invoice=_repo.GetInvoice(selected.Id);
        if(invoice.Balance<=0)throw new InvalidOperationException("Tagihan sudah lunas.");
        var dialog=new TradingDialog("Bayar pemasok · "+invoice.Number,570,470){Owner=this};
        dialog.Hint($"{invoice.SupplierName}\nSisa utang {Money.Format(invoice.Balance)}. Isi sebagian untuk cicilan. Transfer dikonfirmasi manual setelah dana dikirim.");
        var amount=dialog.Field("Nominal pembayaran (Rp)",MoneyInput.Enable(new HintBox { Hint = "Contoh: 500000",Text=invoice.Balance.ToString("N0")}));
        var method=dialog.Field("Metode pembayaran",new ComboBox {ItemsSource=new[]{"Tunai","Transfer"},SelectedIndex=0});
        var reference=dialog.Field("Referensi / bukti transfer",new HintBox { Hint = "Nomor referensi transfer (wajib untuk transfer)",MaxLength=200});
        dialog.Action("Batal",()=>dialog.DialogResult=false);
        dialog.Action("Catat pembayaran",()=>{
            if(!Money.TryParse(amount.Text,out var value))throw new InvalidOperationException("Nominal tidak valid.");
            if(AppMessageBox.Show(dialog,$"Dana {Money.Format(value)} sudah dibayarkan ke pemasok?","Konfirmasi pembayaran",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            _repo.Pay(invoice.Id,value,(string)method.SelectedItem,reference.Text); dialog.DialogResult=true;
        }); dialog.ShowDialog();
    }
    private void ReceiveRefund(SupplierInvoice selected)
    {
        var invoice=_repo.GetInvoice(selected.Id);
        var d=new TradingDialog("Terima refund · "+invoice.Number,600,500){Owner=this};
        d.Hint($"Menunggu refund {Money.Format(invoice.PendingRefund)}. Catat hanya dana yang sudah diterima; boleh sebagian.");
        var amount=d.Field("Nominal diterima",MoneyInput.Enable(new HintBox { Hint = "Contoh: 100000",Text=invoice.PendingRefund.ToString("N0")}));
        var method=d.Field("Metode",new ComboBox{ItemsSource=new[]{"Tunai","Transfer"},SelectedIndex=0});
        var reference=d.Field("Referensi transfer",new HintBox { Hint = "Nomor referensi transfer yang diterima",MaxLength=200});
        d.Action("Catat penerimaan",()=>{
            if(!Money.TryParse(amount.Text,out var value))throw new InvalidOperationException("Nominal tidak valid.");
            if(AppMessageBox.Show(d,"Dana sudah diterima?","Konfirmasi refund",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            _repo.ReceiveRefund(invoice.Id,value,(string)method.SelectedItem,reference.Text); d.DialogResult=true;
        }); d.ShowDialog();
    }
    private void Return(SupplierInvoice selected)
    {
        var invoice=_repo.GetInvoice(selected.Id); var lines=_repo.GetReturnLines(invoice.Id);
        if(lines.Count==0)throw new InvalidOperationException("Tagihan ini tidak memiliki rincian batch penerimaan. Retur stok tersedia untuk penerimaan PO setelah pembaruan ini.");
        var dialog=new TradingDialog("Retur pemasok · "+invoice.Number,820,700){Owner=this};
        dialog.Hint("Isi qty retur dalam satuan dasar, termasuk barang eceran dari pembelian dus. Barang diambil dari batch penerimaan asal. Retur memotong utang terlebih dahulu; kelebihannya dapat ditagih sebagai refund belum diterima.");
        var inputs=new List<(SupplierReturnLine Line,TextBox Input)>();
        foreach(var line in lines)
        {
            var qty=dialog.Field($"{line.Name} · kedaluwarsa {line.ExpiryLabel}\nDiterima {line.ReceivedQty:N0} {line.Unit} (isi {line.Factor:N0}), sudah diretur {line.ReturnedQty:N0} {line.BaseUnit}\nDapat diretur {line.ReturnableQty:N0} {line.BaseUnit} · harga beli {Money.Format(line.UnitCost)}/{line.Unit}",new HintBox { Hint = "Jumlah yang diretur",Text="0",IsEnabled=line.ReturnableQty>0});
            inputs.Add((line,qty));
        }
        var preview=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)}; dialog.Body.Children.Add(preview);
        void UpdatePreview()
        {
            try {
                long total=0;
                foreach(var row in inputs) { if(!Money.TryParse(row.Input.Text,out var qty)||qty<0||qty>row.Line.ReturnableQty)throw new InvalidOperationException("Periksa jumlah retur."); total=checked(total+row.Line.CreditFor(qty)); }
                preview.Text=$"Nilai retur {Money.Format(total)} · potong utang {Money.Format(Math.Min(total,invoice.Balance))} · kelebihan refund {Money.Format(Math.Max(0,total-invoice.Balance))}";
            }catch(Exception ex){preview.Text=ex.Message;}
        }
        foreach(var input in inputs) input.Input.TextChanged+=(_,_)=>UpdatePreview(); UpdatePreview();
        var method=dialog.Field("Metode refund kelebihan (jika ada)",new ComboBox {ItemsSource=new[]{"Belum diterima","Tunai","Transfer"},SelectedIndex=0});
        var reference=dialog.Field("Referensi refund transfer (wajib jika ada refund transfer)",new HintBox { Hint = "Nomor referensi refund yang diterima",MaxLength=200});
        var note=dialog.Field("Alasan retur (wajib)",new HintBox { Hint = "Tulis alasan retur, mis. barang rusak",MaxLength=700});
        dialog.Action("Batal",()=>dialog.DialogResult=false);
        dialog.Action("Simpan retur",()=>{
            var requests=new List<SupplierReturnRequest>();
            long total=0;
            foreach(var row in inputs)
            {
                if(!Money.TryParse(row.Input.Text,out var qty)||qty<0||qty>row.Line.ReturnableQty)throw new InvalidOperationException("Qty retur tidak valid.");
                if(qty>0){requests.Add(new SupplierReturnRequest(row.Line.ReceiptItemId,qty,row.Line.ReturnedQty));total=checked(total+row.Line.CreditFor(qty));}
            }
            var refund=Math.Max(0,total-invoice.Balance);
            if(refund>0 && (string)method.SelectedItem=="Transfer" && string.IsNullOrWhiteSpace(reference.Text))throw new InvalidOperationException("Isi referensi refund transfer yang diterima.");
            if(AppMessageBox.Show(dialog,$"Kembalikan barang ke pemasok dengan nilai {Money.Format(total)}?\nPotong utang: {Money.Format(Math.Min(total,invoice.Balance))}.\nRefund {Money.Format(refund)}: {method.SelectedItem}. Pilih Tunai/Transfer hanya bila dana sudah diterima.","Konfirmasi retur",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            _repo.Return(invoice.Id,requests,(string)method.SelectedItem,note.Text,reference.Text,invoice.Balance); dialog.DialogResult=true;
        }); dialog.ShowDialog();
    }
}
