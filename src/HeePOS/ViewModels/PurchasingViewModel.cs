using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class PurchasingViewModel : ObservableObject, IRefreshable
{
    private readonly SupplierRepository _suppliers;
    private readonly PurchaseOrderRepository _orders;
    private readonly ProductRepository _products;
    private readonly DialogService _dialogs;
    private readonly ReceiptService _receipt;

    private string _supplierSearch = "";
    private bool _supplierIncludeInactive;
    private Supplier? _selectedSupplier;
    private PurchaseOrder? _selectedOrder;
    private string _orderStatus = "";
    private DateTime _orderFrom = DateTime.Today.AddDays(-90);
    private DateTime _orderTo = DateTime.Today;
    private string _supplierStatus = "";
    private string _orderStatusText = "";

    public PurchasingViewModel(SupplierRepository suppliers, PurchaseOrderRepository orders,
        ProductRepository products, DialogService dialogs, ReceiptService? receipt = null)
    {
        _suppliers = suppliers;
        _orders = orders;
        _products = products;
        _dialogs = dialogs;
        _receipt = receipt ?? new ReceiptService(new SettingsRepository());

        FinanceCommand = new RelayCommand(() => {
            if (!_dialogs.RequireOwner()) return;
            try { new SupplierFinanceWindow(_dialogs) { Owner=System.Windows.Application.Current.MainWindow }.ShowDialog(); }
            catch(Exception ex) { _dialogs.Error(ex.Message, "Utang & Retur Pemasok"); }
        });
        RefreshCommand = new RelayCommand(Refresh);
        ReorderCommand = new RelayCommand(() => {
            try {
                var order = OperationsDialogs.Reorder(System.Windows.Application.Current.MainWindow, _dialogs);
                if (order is null) return;
                OrderFrom = DateTime.Today.AddDays(-90); OrderTo = DateTime.Today; OrderStatus = "Draf";
                RefreshOrders(); SelectedOrder = Orders.FirstOrDefault(o => o.Id == order.Id);
                _dialogs.Info($"Draf {order.Number} disimpan. Buka tab Purchase Order untuk memeriksa harga dan jumlah sebelum dipesan.", "Belanja ulang");
            } catch (Exception ex) { _dialogs.Error(ex.Message, "Saran belanja ulang"); }
        });
        NewSupplierCommand = new RelayCommand(NewSupplier);
        EditSupplierCommand = new RelayCommand(EditSupplier, () => SelectedSupplier is not null);
        ToggleSupplierCommand = new RelayCommand(ToggleSupplier, () => SelectedSupplier is not null);
        NewOrderCommand = new RelayCommand(NewOrder);
        PrintOrderCommand = new RelayCommand(PrintOrder, () => SelectedOrder is not null);
        SavePdfOrderCommand = new RelayCommand(SavePdfOrder, () => SelectedOrder is not null);
        EditOrderCommand = new RelayCommand(EditOrder, () => SelectedOrder is { Status: "Draft" });
        MarkOrderedCommand = new RelayCommand(() => ChangeStatus("Ordered"),
            () => SelectedOrder is { Status: "Draft" });
        ReceiveOrderCommand = new RelayCommand(ReceiveOrder,
            () => SelectedOrder is { Status: "Draft" or "Ordered" or "PartiallyReceived" });
        CancelOrderCommand = new RelayCommand(() => ChangeStatus("Cancelled"),
            () => SelectedOrder is { Status: "Draft" });

        Refresh();
    }

    public ObservableCollection<Supplier> Suppliers { get; } = new();
    public ObservableCollection<PurchaseOrder> Orders { get; } = new();
    public ObservableCollection<PurchaseOrderItem> SelectedOrderItems { get; } = new();

    public RelayCommand FinanceCommand { get; }
    public RelayCommand ReorderCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand NewSupplierCommand { get; }
    public RelayCommand EditSupplierCommand { get; }
    public RelayCommand ToggleSupplierCommand { get; }
    public RelayCommand NewOrderCommand { get; }
    public RelayCommand PrintOrderCommand { get; }
    public RelayCommand SavePdfOrderCommand { get; }
    public RelayCommand EditOrderCommand { get; }
    public RelayCommand MarkOrderedCommand { get; }
    public RelayCommand ReceiveOrderCommand { get; }
    public RelayCommand CancelOrderCommand { get; }

    public string SupplierSearch
    {
        get => _supplierSearch;
        set { if (Set(ref _supplierSearch, value)) RefreshSuppliers(); }
    }

    public bool SupplierIncludeInactive
    {
        get => _supplierIncludeInactive;
        set { if (Set(ref _supplierIncludeInactive, value)) RefreshSuppliers(); }
    }

    public Supplier? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (!Set(ref _selectedSupplier, value)) return;
            OnPropertyChanged(nameof(ToggleSupplierLabel));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public string ToggleSupplierLabel => SelectedSupplier is { IsActive: false } ? "Aktifkan" : "Nonaktifkan";
    public string SupplierStatus { get => _supplierStatus; set => Set(ref _supplierStatus, value); }

    public PurchaseOrder? SelectedOrder
    {
        get => _selectedOrder;
        set
        {
            if (!Set(ref _selectedOrder, value)) return;
            LoadSelectedOrder();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public string OrderStatus
    {
        get => _orderStatus;
        set { if (Set(ref _orderStatus, value)) RefreshOrders(); }
    }

    public DateTime OrderFrom
    {
        get => _orderFrom;
        set { if (Set(ref _orderFrom, value)) RefreshOrders(); }
    }

    public DateTime OrderTo
    {
        get => _orderTo;
        set { if (Set(ref _orderTo, value)) RefreshOrders(); }
    }

    public string OrderStatusText { get => _orderStatusText; set => Set(ref _orderStatusText, value); }

    public void Refresh()
    {
        RefreshSuppliers();
        RefreshOrders();
    }

    private void RefreshSuppliers()
    {
        Suppliers.Clear();
        var query = (SupplierSearch ?? "").Trim();
        var list = SupplierIncludeInactive ? _suppliers.GetAll(true) : _suppliers.GetAll();
        if (query.Length > 0)
            list = list.Where(s =>
                s.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Phone.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Address.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var supplier in list) Suppliers.Add(supplier);
        SupplierStatus = $"{Suppliers.Count:N0} pemasok.";
    }

    private void RefreshOrders()
    {
        Orders.Clear();
        var status = OrderStatus switch
        {
            "Draf" => "Draft",
            "Dipesan" => "Ordered",
            "Diterima sebagian" => "PartiallyReceived",
            "Diterima" => "Received",
            "Dibatalkan" => "Cancelled",
            _ => null
        };
        foreach (var order in _orders.GetAll(OrderFrom, OrderTo, status)) Orders.Add(order);
        OrderStatusText = $"{Orders.Count:N0} PO.";
    }

    private void LoadSelectedOrder()
    {
        SelectedOrderItems.Clear();
        if (SelectedOrder is null) return;
        var full = _orders.GetById(SelectedOrder.Id);
        if (full is null) return;
        foreach (var line in full.Items) SelectedOrderItems.Add(line);
    }

    private void NewSupplier()
    {
        var dialog = new SupplierEditorDialog(null, _suppliers)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true) RefreshSuppliers();
    }

    private void PrintOrder()
    {
        if (SelectedOrder is null) return;
        try
        {
            var order = _orders.GetById(SelectedOrder.Id)
                ?? throw new InvalidOperationException("PO tidak ditemukan.");
            _receipt.PrintReport("PURCHASE ORDER", InventoryDocuments.PurchaseOrder(order));
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Cetak PO"); }
    }

    private void SavePdfOrder()
    {
        if (SelectedOrder is null) return;
        try
        {
            var order = _orders.GetById(SelectedOrder.Id)
                ?? throw new InvalidOperationException("PO tidak ditemukan.");
            _dialogs.SaveReportPdf("PURCHASE ORDER", InventoryDocuments.PurchaseOrder(order),
                $"PO-{order.Number}.pdf");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Simpan PDF PO"); }
    }

    private void EditSupplier()
    {
        if (SelectedSupplier is null) return;
        var dialog = new SupplierEditorDialog(SelectedSupplier, _suppliers)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true) RefreshSuppliers();
    }

    private void ToggleSupplier()
    {
        if (SelectedSupplier is null) return;
        var activate = !SelectedSupplier.IsActive;
        if (!_dialogs.Confirm(
                $"{(activate ? "Aktifkan" : "Nonaktifkan")} pemasok {SelectedSupplier.Name}?",
                "Pemasok")) return;
        try
        {
            _suppliers.SetActive(SelectedSupplier.Id, activate);
            RefreshSuppliers();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Pemasok"); }
    }

    private void NewOrder()
    {
        var suppliers = _suppliers.GetAll();
        if (suppliers.Count == 0)
        {
            _dialogs.Info("Tambahkan pemasok terlebih dahulu.", "Purchase Order");
            return;
        }
        if (_products.GetAll(limit: 1).Count == 0)
        {
            _dialogs.Info("Tambahkan produk terlebih dahulu.", "Purchase Order");
            return;
        }

        var dialog = new PurchaseOrderDialog(null, suppliers, _orders, _products)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true)
        {
            RefreshOrders();
            _dialogs.Info("Purchase order disimpan.", "Purchase Order");
        }
    }

    private void EditOrder()
    {
        if (SelectedOrder is not { Status: "Draft" }) return;
        var full = _orders.GetById(SelectedOrder.Id);
        if (full is null) return;
        var dialog = new PurchaseOrderDialog(full, _suppliers.GetAll(), _orders, _products)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true)
        {
            RefreshOrders();
            _dialogs.Info("Purchase order diperbarui.", "Purchase Order");
        }
    }

    private void ChangeStatus(string status)
    {
        if (SelectedOrder is null) return;
        var label = status == "Ordered" ? "tandai dipesan" : "batalkan";
        if (!_dialogs.Confirm($"Yakin {label} PO {SelectedOrder.Number}?", "Purchase Order")) return;
        try
        {
            _orders.SetStatus(SelectedOrder.Id, status);
            RefreshOrders();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Purchase Order"); }
    }

    private void ReceiveOrder()
    {
        if (SelectedOrder is null) return;
        if (!_dialogs.RequireOwner()) return;
        try
        {
            var order = _orders.GetById(SelectedOrder.Id);
            if (order is null) return;
            var dialog = new PurchaseReceiptDialog(order, _orders)
            {
                Owner = System.Windows.Application.Current.MainWindow
            };
            if (dialog.ShowDialog() != true) return;
            RefreshOrders();
            SelectedOrder = Orders.FirstOrDefault(o => o.Id == order.Id);
            _dialogs.Info("Penerimaan disimpan dan stok telah ditambahkan.", "Terima PO");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Terima PO"); }
    }
}
