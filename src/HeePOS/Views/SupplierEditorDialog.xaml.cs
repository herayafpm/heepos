using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Views;

public partial class SupplierEditorDialog : Window
{
    private readonly SupplierRepository _suppliers;
    private readonly Supplier _supplier;

    public SupplierEditorDialog(Supplier? supplier, SupplierRepository suppliers)
    {
        InitializeComponent();
        _suppliers = suppliers;
        _supplier = supplier ?? new Supplier();
        if (supplier is not null)
        {
            HeaderText.Text = "Ubah Pemasok";
            NameBox.Text = supplier.Name;
            PhoneBox.Text = supplier.Phone;
            AddressBox.Text = supplier.Address;
            NoteBox.Text = supplier.Note;
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            _supplier.Name = NameBox.Text.Trim();
            _supplier.Phone = PhoneBox.Text.Trim();
            _supplier.Address = AddressBox.Text.Trim();
            _supplier.Note = NoteBox.Text.Trim();
            _suppliers.Save(_supplier);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("supplier.editor", "Gagal menyimpan pemasok", ex);
            ErrorText.Text = ex.Message;
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }
}
