using System;
using System.Linq;
using System.Threading.Tasks;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ProductCatalogViewModelTests
{
    private readonly ProductRepository _products = new();
    private readonly string _tag = "VM-KAT-" + Guid.NewGuid().ToString("N")[..10];

    private ProductsViewModel CreateViewModel()
    {
        var settings = new SettingsRepository();
        var dialogs = new DialogService(new AuthService(settings), new ReceiptService(settings), settings);
        return new ProductsViewModel(_products, new ExcelService(_products), dialogs);
    }

    private void Save(string suffix)
        => _products.Save(new Product
        {
            Barcode = _tag + "-" + suffix,
            Name = _tag + " " + suffix,
            SellPrice = 1_000,
            CostPrice = 500
        });

    [Fact]
    public async Task Catalog_loads_asynchronously_and_paginates()
    {
        for (var i = 0; i < 105; i++) Save(i.ToString("000"));

        var viewModel = CreateViewModel();
        viewModel.SearchText = _tag;
        await viewModel.PendingLoad;

        Assert.Equal(100, viewModel.Products.Count);
        Assert.True(viewModel.NextPageCommand.CanExecute(null));
        Assert.Equal("Halaman 1", viewModel.PageLabel);

        viewModel.NextPageCommand.Execute(null);
        await viewModel.PendingLoad;

        Assert.Equal(5, viewModel.Products.Count);
        Assert.False(viewModel.NextPageCommand.CanExecute(null));
        Assert.Equal("Halaman 2", viewModel.PageLabel);
    }

    [Fact]
    public async Task Latest_search_wins_and_old_request_does_not_overwrite_it()
    {
        Save("alpha");
        Save("Bravo");
        Save("Pilih-Target");

        var viewModel = CreateViewModel();
        viewModel.SearchText = _tag;
        var stale = viewModel.PendingLoad;
        viewModel.SearchText = _tag + " Pilih-Target";
        await viewModel.PendingLoad;
        await stale;

        var product = Assert.Single(viewModel.Products);
        Assert.EndsWith("Pilih-Target", product.Name, StringComparison.Ordinal);
        Assert.Equal("Halaman 1", viewModel.PageLabel);
        Assert.False(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.False(viewModel.NextPageCommand.CanExecute(null));
    }
}
