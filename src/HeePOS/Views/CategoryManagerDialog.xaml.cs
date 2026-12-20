using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Views;

public partial class CategoryManagerDialog : Window
{
    private readonly ProductRepository _products;
    private readonly ObservableCollection<CategoryInfo> _categories = new();

    public CategoryManagerDialog(ProductRepository products)
    {
        InitializeComponent();
        _products = products;
        CategoryGrid.ItemsSource = _categories;
        Refresh();
    }

    private void Refresh()
    {
        _categories.Clear();
        foreach (var category in _products.GetCategoryUsage()) _categories.Add(category);
    }

    private CategoryInfo? Selected => CategoryGrid.SelectedItem as CategoryInfo;

    private void CategoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not null) NameBox.Text = Selected.Name;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = NameBox.Text.Trim();
            if (name.Length == 0)
            {
                StatusText.Text = "Nama kategori wajib diisi.";
                return;
            }

            _products.AddCategory(name);
            Refresh();
            NameBox.Text = "";
            StatusText.Text = $"Kategori \"{name}\" ditambahkan.";
        }
        catch (Exception ex)
        {
            AppLog.Error("category.add", "Gagal menambah kategori", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is null)
        {
            StatusText.Text = "Pilih kategori yang akan diubah.";
            return;
        }

        try
        {
            var oldName = Selected.Name;
            var newName = NameBox.Text.Trim();
            if (newName.Length == 0)
            {
                StatusText.Text = "Nama kategori baru wajib diisi.";
                return;
            }

            _products.RenameCategory(oldName, newName);
            Refresh();
            StatusText.Text = $"Kategori \"{oldName}\" diubah menjadi \"{newName}\".";
        }
        catch (Exception ex)
        {
            AppLog.Error("category.rename", "Gagal mengubah kategori", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is null)
        {
            StatusText.Text = "Pilih kategori yang akan dihapus.";
            return;
        }

        var name = Selected.Name;
        if (AppMessageBox.Show(this, $"Hapus kategori \"{name}\"?", "Hapus Kategori",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            _products.DeleteCategory(name);
            Refresh();
            NameBox.Text = "";
            StatusText.Text = $"Kategori \"{name}\" dihapus.";
        }
        catch (Exception ex)
        {
            AppLog.Error("category.delete", "Gagal menghapus kategori", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
