using HeePOS.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

internal static class ProductUnitsDialog
{
    internal static void Show(Product product, Window owner)
    {
        var repo = new ProductUnitRepository();
        var dialog = new TradingDialog("Satuan tambahan · " + product.Name, 720, 690) { Owner = owner };
        dialog.Hint($"Stok disimpan dalam {product.Unit}. Contoh: dus, isi 12 berarti 1 dus = 12 {product.Unit}. Harga jual diisi per satuan tambahan. Nonaktifkan satuan yang tidak dipakai.");
        var list = dialog.Field("Satuan tersimpan", new ListBox { Height = 130, DisplayMemberPath = "Label" });
        var name = dialog.Field("Nama satuan", new HintBox { Hint = "Contoh: Dus, Karton, Lusin", MaxLength = 40 });
        var factor = dialog.Field($"Isi dalam {product.Unit}", new HintBox { Hint = "Jumlah satuan dasar dalam 1 satuan ini, mis. 12", Text = "1" });
        var barcode = dialog.Field("Barcode satuan (opsional)", new HintBox { Hint = "Scan atau ketik barcode kemasan (opsional)", MaxLength = 100 });
        var price = dialog.Field("Harga jual per satuan (Rp)", MoneyInput.Enable(new HintBox { Hint = "Contoh: 55000", Text = "0" }));
        var active = dialog.Field("Status", new CheckBox { Content = "Aktif", IsChecked = true });
        long id = 0;
        void Load() { list.ItemsSource = repo.GetAll(product.Id, true); }
        void New() { id = 0; list.SelectedItem = null; name.Text = ""; factor.Text = "1"; barcode.Text = ""; price.Text = "0"; active.IsChecked = true; }
        list.SelectionChanged += (_,_) => { if (list.SelectedItem is not ProductUnit unit) return; id=unit.Id; name.Text=unit.Name; factor.Text=unit.Factor.ToString(); barcode.Text=unit.Barcode; price.Text=unit.SellPrice.ToString("N0"); active.IsChecked=unit.IsActive; };
        dialog.Action("Baru", New);
        dialog.Action("Simpan satuan", () => {
            if (!Money.TryParse(factor.Text, out var f) || !Money.TryParse(price.Text, out var p)) throw new InvalidOperationException("Isi konversi dan harga dalam bilangan bulat.");
            repo.Save(new ProductUnit { Id=id, ProductId=product.Id, Name=name.Text, Factor=f, Barcode=barcode.Text, SellPrice=p, IsActive=active.IsChecked==true });
            Load(); New();
        });
        dialog.Action("Tutup", () => dialog.DialogResult = true); Load(); dialog.ShowDialog();
    }

    internal static ProductUnit? Pick(Product product)
    {
        var dialog = new TradingDialog("Pilih satuan · " + product.Name, 580, 390) { Owner = AppWindows.Owner };
        var units = new List<ProductUnit> { new() { ProductId=product.Id, Name=product.Unit, Factor=1, SellPrice=product.SellPrice } };
        units.AddRange(new ProductUnitRepository().GetAll(product.Id));
        var list = dialog.Field("Satuan penjualan", new ComboBox { ItemsSource=units, DisplayMemberPath="Label", SelectedIndex=0 });
        ProductUnit? selected = null;
        dialog.Action("Batal", () => dialog.DialogResult=false);
        dialog.Action("Pilih", () => { selected=list.SelectedItem as ProductUnit; dialog.DialogResult=true; });
        return dialog.ShowDialog()==true ? selected : null;
    }
}
