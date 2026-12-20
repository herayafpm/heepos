using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class CartItem : ObservableObject
{
    private readonly CashierViewModel _owner;
    private long _qty;
    private long _discountAmount;

    private readonly long? _scaleGrams;

    public CartItem(Product product, CashierViewModel owner, long? fixedUnitPrice = null, long? qty = null, long? scaleGrams = null)
    {
        _scaleGrams = scaleGrams;
        Product = product;
        _owner = owner;
        _fixedUnitPrice = fixedUnitPrice;
        _effectivePrice = fixedUnitPrice;
        _qty = qty ?? 1;
    }

    public Product Product { get; }
    public string Name => Product.Name;
    public string Barcode => string.IsNullOrEmpty(Product.SaleUnit?.Barcode) ? Product.Barcode : Product.SaleUnit.Barcode;
    public string Unit => _scaleGrams.HasValue ? $"{_scaleGrams.Value:N0} g" : Product.SaleUnit?.Name ?? Product.Unit;
    public long UnitFactor => _scaleGrams ?? Product.SaleUnit?.Factor ?? 1;
    private long? _effectivePrice;
    public long UnitPrice => _effectivePrice ?? (Product.SaleUnit?.SellPrice ?? Product.SellPrice);
    private readonly long? _fixedUnitPrice;
    public bool IsScalePrice => _fixedUnitPrice.HasValue;
    internal HeldCartLine ToLine() => new(Product.Id, Product.SaleUnit?.Id, Qty, DiscountAmount, _fixedUnitPrice, _scaleGrams);
    public void RefreshPrice(bool member)
    {
        if (_fixedUnitPrice.HasValue)
            _effectivePrice = _fixedUnitPrice;
        else
            _effectivePrice = RetailPricing.Price(Product.Id, Product.SaleUnit?.Id, Qty, member, Product.SaleUnit?.SellPrice ?? Product.SellPrice);
        _discountAmount = Math.Min(_discountAmount, Gross);
        OnPropertyChanged(nameof(UnitPrice)); OnPropertyChanged(nameof(Gross)); OnPropertyChanged(nameof(LineTotal));
        OnPropertyChanged(nameof(DiscountAmount)); OnPropertyChanged(nameof(DiscountLabel));
    }
    public long Stock => Available(Product) / UnitFactor;
    /// <summary>Stok yang boleh dijual; jasa tidak dibatasi.</summary>
    internal static long Available(Product product) => product.IsStockless ? long.MaxValue : product.Stock;

    public long Qty
    {
        get => _qty;
        set
        {
            if (value < 1) throw new InvalidOperationException("Jumlah harus lebih dari nol.");
            var clamped = value;
            _ = checked(clamped * UnitFactor);
            _ = checked(clamped * UnitPrice);
            if (!Set(ref _qty, clamped)) return;
            if (_discountAmount > Gross)
            {
                _discountAmount = Gross;
                OnPropertyChanged(nameof(DiscountAmount));
                OnPropertyChanged(nameof(DiscountLabel));
            }
            OnPropertyChanged(nameof(Gross));
            OnPropertyChanged(nameof(LineTotal));
            _owner.Recalculate();
        }
    }

    public long Gross => UnitPrice * Qty;

    public long DiscountAmount
    {
        get => _discountAmount;
        set
        {
            var clamped = Math.Clamp(value, 0, Gross);
            if (!Set(ref _discountAmount, clamped)) return;
            OnPropertyChanged(nameof(LineTotal));
            OnPropertyChanged(nameof(DiscountLabel));
            _owner.Recalculate();
        }
    }

    public long LineTotal => Gross - DiscountAmount;

    public string DiscountLabel => DiscountAmount > 0 ? "-" + Money.FormatShort(DiscountAmount) : "";

    public void Increment()
    {
        if (Qty < Stock) Qty++;
    }

    public void Decrement()
    {
        if (Qty > 1) Qty--;
    }
}

public sealed class PaymentOption
{
    public string Name { get; init; } = "";
    public bool IsEnabled { get; init; }
}

public sealed class CashierViewModel : ObservableObject, IRefreshable
{
    private long? _heldCartId;
    private long _heldCartRevision;
    private string _heldCartLabel = "";
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly ProductRepository _products;
    private readonly SaleRepository _sales;
    private readonly SettingsRepository _settings;
    private readonly DialogService _dialogs;
    private readonly MemberRepository _members;
    private readonly CashDrawerRepository _cash;

    private string _scanText = "";
    private string _cashReceivedText = "";
    private long _cashReceived;
    private long _transactionDiscount;
    private string _transactionDiscountLabel = "";
    private PaymentOption? _selectedPayment;
    private PaymentAccount? _selectedAccount;
    private Product? _selectedSearchResult;
    private CartItem? _selectedItem;
    private bool _showSearchResults;
    private BitmapImage? _qrisImage;
    private string _qrisMessage = "";
    private string _status = "Siap menerima barcode.";
    private Member? _selectedMember;
    private string _memberLookupText = "";
    private string _memberMessage = "";
    private long _pointsToRedeem;

    public CashierViewModel(ProductRepository products, SaleRepository sales, SettingsRepository settings,
        DialogService dialogs, MemberRepository members, CashDrawerRepository cash)
    {
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); UpdateSearch(); };
        _products = products;
        _sales = sales;
        _settings = settings;
        _dialogs = dialogs;
        _members = members;
        _cash = cash;

        AddProductCommand = new RelayCommand(SubmitScan, () => !string.IsNullOrWhiteSpace(ScanText) || (ShowSearchResults && SelectedSearchResult is not null));
        RemoveItemCommand = new RelayCommand(RemoveSelected, () => SelectedItem is not null);
        IncreaseCommand = new RelayCommand(() => SelectedItem?.Increment(), () => SelectedItem is not null);
        DecreaseCommand = new RelayCommand(() => SelectedItem?.Decrement(), () => SelectedItem is not null);
        ChooseUnitCommand = new RelayCommand(ChooseUnit, () => SelectedItem is not null);
        ClearCommand = new RelayCommand(ConfirmClearCart, () => Items.Count > 0);
        SaveCartCommand = new RelayCommand(SaveCart, () => Items.Count > 0);
        ResumeCartCommand = new RelayCommand(ResumeCart, () => Items.Count == 0);
        DiscountItemCommand = new RelayCommand(DiscountItem, () => SelectedItem is not null);
        DiscountTransactionCommand = new RelayCommand(DiscountTransaction, () => Items.Count > 0);
        ClearTransactionDiscountCommand = new RelayCommand(ClearTransactionDiscount,
            () => TransactionDiscount > 0);
        CashExactCommand = new RelayCommand(() => CashReceived = Total, () => Total > 0);
        CashRoundCommand = new RelayCommand(SetQuickCash);
        OpenPaymentCommand = new RelayCommand(OpenPayment, CanCheckout);
        CheckoutCommand = new RelayCommand(Checkout, CanCheckout);
        SplitPaymentCommand = new RelayCommand(SplitPayment, CanCheckout);
        FindMemberCommand = new RelayCommand(FindMember);
        ClearMemberCommand = new RelayCommand(ClearMember, () => SelectedMember is not null);
        RedeemPointsCommand = new RelayCommand(RedeemPoints, () => SelectedMember is not null);
        RefreshCommand = new RelayCommand(Refresh);

        Refresh();
        RestoreDraft();
    }

    public ObservableCollection<CartItem> Items { get; } = new();
    public ObservableCollection<Product> SearchResults { get; } = new();
    public ObservableCollection<PaymentOption> PaymentOptions { get; } = new();
    public ObservableCollection<PaymentAccount> PaymentAccounts { get; } = new();

    public RelayCommand AddProductCommand { get; }
    public RelayCommand RemoveItemCommand { get; }
    public RelayCommand IncreaseCommand { get; }
    public RelayCommand DecreaseCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand ChooseUnitCommand { get; }
    public RelayCommand SaveCartCommand { get; }
    public RelayCommand ResumeCartCommand { get; }
    public RelayCommand DiscountItemCommand { get; }
    public RelayCommand DiscountTransactionCommand { get; }
    public RelayCommand ClearTransactionDiscountCommand { get; }
    public RelayCommand CashExactCommand { get; }
    public RelayCommand CashRoundCommand { get; }
    public RelayCommand OpenPaymentCommand { get; }
    public RelayCommand CheckoutCommand { get; }
    public RelayCommand SplitPaymentCommand { get; }
    public RelayCommand FindMemberCommand { get; }
    public RelayCommand ClearMemberCommand { get; }
    public RelayCommand RedeemPointsCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public Action? FocusScanRequested { get; set; }
    public Func<bool>? CommitCartRequested { get; set; }
    public Action? PaymentRequested { get; set; }
    public Action? SaleCompleted { get; set; }

    private bool CommitCart()
    {
        if (CommitCartRequested?.Invoke() != false) return true;
        _dialogs.Info("Perbaiki jumlah barang pada keranjang terlebih dahulu.", "Keranjang");
        return false;
    }

    public string ScanText
    {
        get => _scanText;
        set
        {
            if (!Set(ref _scanText, value)) return;
            _searchTimer.Stop();
            SearchResults.Clear(); SelectedSearchResult = null; ShowSearchResults = false;
            if (!string.IsNullOrWhiteSpace(value)) _searchTimer.Start();
        }
    }

    public Product? SelectedSearchResult
    {
        get => _selectedSearchResult;
        set => Set(ref _selectedSearchResult, value);
    }

    public CartItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (!Set(ref _selectedItem, value)) return;
            OnPropertyChanged(nameof(HasSelectedItem));
        }
    }

    public bool HasSelectedItem => SelectedItem is not null;
    public bool ShowSearchResults { get => _showSearchResults; set => Set(ref _showSearchResults, value); }
    public bool HasItems => Items.Count > 0;
    public bool HasNoItems => !HasItems;

    public long Subtotal { get; private set; }
    public long ItemDiscountTotal { get; private set; }
    public long TransactionDiscount
    {
        get => _transactionDiscount;
        private set => Set(ref _transactionDiscount, value);
    }
    public string TransactionDiscountLabel
    {
        get => _transactionDiscountLabel;
        private set => Set(ref _transactionDiscountLabel, value);
    }

    public bool TaxEnabled => _settings.TaxEnabled;
    public decimal TaxRate => _settings.TaxRate;
    public bool TaxIncluded => _settings.TaxIncluded;
    public long TaxAmount { get; private set; }
    public long Total { get; private set; }
    /// <summary>Total sebelum pembulatan tunai.</summary>
    public long ExactTotal { get; private set; }
    public long Rounding { get; private set; }
    public bool HasRounding => Rounding > 0;

    private void ApplyRounding()
    {
        Rounding = IsCash ? CashRounding.Amount(ExactTotal, _settings.CashRoundingStep) : 0;
        Total = ExactTotal - Rounding;
        PointsEarnedPreview = SelectedMember is not null && Total > 0 ? _loyaltyRules.Earn(Total) : 0;
        OnPropertyChanged(nameof(Rounding));
        OnPropertyChanged(nameof(HasRounding));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(PointsEarnedPreview));
        OnPropertyChanged(nameof(Change));
    }
    public long MemberDiscount { get; private set; }
    private LoyaltyRules _loyaltyRules = new();
    public long PointsEarnedPreview { get; private set; }
    public string TaxLabel => $"Pajak ({TaxRate:0.##}%)" + (TaxIncluded ? " termasuk" : "");

    public Member? SelectedMember
    {
        get => _selectedMember;
        private set
        {
            if (!Set(ref _selectedMember, value)) return;
            _pointsToRedeem = 0;
            MemberMessage = value is null
                ? ""
                : $"{value.Name} · {value.Points:N0} poin · belanja {Money.Format(value.TotalSpend)}"
                  + (value.CreditLimit > 0 ? $" · sisa kasbon {Money.Format(value.CreditAvailable)}" : "");
            SyncKasbonOption();
            OnPropertyChanged(nameof(HasMember));
            OnPropertyChanged(nameof(MemberName));
            OnPropertyChanged(nameof(MemberPoints));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            Recalculate();
        }
    }

    public string MemberLookupText { get => _memberLookupText; set => Set(ref _memberLookupText, value); }
    public string MemberMessage { get => _memberMessage; private set => Set(ref _memberMessage, value); }
    public bool HasMember => SelectedMember is not null;
    public string MemberName => SelectedMember?.Name ?? "";
    public long MemberPoints => SelectedMember?.Points ?? 0;
    public long PointsToRedeem
    {
        get => _pointsToRedeem;
        private set
        {
            if (!Set(ref _pointsToRedeem, value)) return;
            OnPropertyChanged(nameof(RedeemLabel));
            Recalculate();
        }
    }
    public string RedeemLabel => PointsToRedeem > 0
        ? $"Tukar {PointsToRedeem:N0} poin (Rp {_loyaltyRules.Discount(PointsToRedeem):N0})"
        : "Tukar Poin";

    public string CashReceivedText
    {
        get => _cashReceivedText;
        set
        {
            if (!Set(ref _cashReceivedText, value)) return;
            if (Money.TryParse(value, out var parsed)) _cashReceived = parsed;
            else _cashReceived = 0;
            OnPropertyChanged(nameof(CashReceived));
            OnPropertyChanged(nameof(Change));
        }
    }

    public long CashReceived
    {
        get => _cashReceived;
        set
        {
            if (!Set(ref _cashReceived, value)) return;
            _cashReceivedText = value == 0 ? "" : value.ToString("N0");
            OnPropertyChanged(nameof(CashReceivedText));
            OnPropertyChanged(nameof(Change));
        }
    }

    public string CheckoutHint => Items.Count > 0 && Total <= 0
        ? "Total transaksi harus lebih dari nol. Periksa harga atau kurangi diskon."
        : $"Selesaikan pembayaran ({Shortcuts[ShortcutAction.Payment]}).";

    public long Change => Math.Max(0, CashReceived - Total);

    public PaymentOption? SelectedPayment
    {
        get => _selectedPayment;
        set
        {
            var wasCash = IsCash;
            if (!Set(ref _selectedPayment, value)) return;
            ApplyRounding();
            OnPropertyChanged(nameof(IsCash));
            OnPropertyChanged(nameof(IsQris));
            OnPropertyChanged(nameof(IsTransfer));
            if (IsQris) BuildQris();
            else QrisImage = null;
            if (IsCash && (CashReceived == 0 || !wasCash)) CashReceived = Total;
            if (!IsCash) CashReceived = Total;
        }
    }

    // Kasbon hanya tersedia bila member terpilih memiliki batas kasbon.
    private void SyncKasbonOption()
    {
        var existing = PaymentOptions.FirstOrDefault(p => p.Name == "Kasbon");
        var wanted = _selectedMember is { IsActive: true, CreditLimit: > 0 };
        if (wanted && existing is null) PaymentOptions.Add(new PaymentOption { Name = "Kasbon", IsEnabled = true });
        else if (!wanted && existing is not null)
        {
            var wasSelected = ReferenceEquals(SelectedPayment, existing);
            PaymentOptions.Remove(existing);
            if (wasSelected) SelectedPayment = PaymentOptions.FirstOrDefault();
        }
    }

    public bool IsCash => SelectedPayment?.Name == "Tunai";
    public bool IsQris => SelectedPayment?.Name == "QRIS";
    public bool IsTransfer => SelectedPayment?.Name == "Transfer";

    public PaymentAccount? SelectedAccount
    {
        get => _selectedAccount;
        set => Set(ref _selectedAccount, value);
    }

    public BitmapImage? QrisImage { get => _qrisImage; private set => Set(ref _qrisImage, value); }
    public string QrisMessage { get => _qrisMessage; private set => Set(ref _qrisMessage, value); }
    public string Status { get => _status; set => Set(ref _status, value); }

    public Shortcuts Shortcuts { get; private set; } = Shortcuts.Defaults;
    public string PriceCheckLabel => $"Cek harga ({Shortcuts[ShortcutAction.PriceCheck]})";
    public string DiscountLabel => $"Diskon Transaksi ({Shortcuts[ShortcutAction.DiscountTransaction]})";
    public string PayLabel => $"BAYAR  ({Shortcuts[ShortcutAction.Payment]})";
    public string PayNowLabel => $"BAYAR SEKARANG  ({Shortcuts[ShortcutAction.Payment]})";

    public void Refresh()
    {
        Shortcuts = Shortcuts.Load(_settings);
        foreach (var label in new[] { nameof(PriceCheckLabel), nameof(DiscountLabel), nameof(PayLabel), nameof(PayNowLabel), nameof(CheckoutHint) })
            OnPropertyChanged(label);
        _loyaltyRules = LoyaltyRules.Read(_settings);
        PaymentOptions.Clear();
        if (_settings.CashEnabled) PaymentOptions.Add(new PaymentOption { Name = "Tunai", IsEnabled = true });
        if (_settings.QrisEnabled) PaymentOptions.Add(new PaymentOption { Name = "QRIS", IsEnabled = true });
        if (_settings.TransferEnabled) PaymentOptions.Add(new PaymentOption { Name = "Transfer", IsEnabled = true });

        PaymentAccounts.Clear();
        foreach (var account in _settings.PaymentAccounts) PaymentAccounts.Add(account);

        var previous = SelectedPayment?.Name;
        SyncKasbonOption();
        SelectedPayment = PaymentOptions.FirstOrDefault(p => p.Name == previous)
                          ?? PaymentOptions.FirstOrDefault();

        SelectedAccount = PaymentAccounts.FirstOrDefault();
        LoadFavorites();
        Recalculate();
        DisplayRequested?.Invoke();
    }

    public ObservableCollection<Product> Favorites { get; } = new();
    public bool HasFavorites => Favorites.Count > 0;
    public string StoreName => _settings.StoreName;
    public bool CustomerDisplayEnabled => _settings.CustomerDisplayEnabled;
    public RelayCommand AddFavoriteCommand => _addFavorite ??= new RelayCommand(AddFavorite);
    private RelayCommand? _addFavorite;
    public RelayCommand PriceCheckCommand => _priceCheck ??= new RelayCommand(() => PriceCheckRequested?.Invoke());
    private RelayCommand? _priceCheck;
    public Action? PriceCheckRequested { get; set; }
    public Action? DisplayRequested { get; set; }

    private void LoadFavorites()
    {
        Favorites.Clear();
        foreach (var product in _products.GetFavorites()) Favorites.Add(product);
        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(StoreName));
    }

    private void AddFavorite(object? parameter)
    {
        if (parameter is not Product favorite || !CommitCart()) return;
        // Ambil ulang agar harga dan stok yang dipakai terkini.
        var product = _products.GetById(favorite.Id);
        if (product is { IsActive: true }) AddProduct(product);
        FocusScanRequested?.Invoke();
    }

    /// <summary>Cari produk untuk Cek Harga tanpa mengubah keranjang.</summary>
    public Product? LookupPrice(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        if (ScaleBarcode.TryParse(text, _settings, out var scale) && _products.GetByScalePlu(scale.Plu) is { } weighed)
            return weighed;
        var product = _products.GetByBarcode(text) ?? _products.Search(text, 1).FirstOrDefault();
        return product;
    }

    private void UpdateSearch()
    {
        SearchResults.Clear();
        var query = (ScanText ?? "").Trim();
        if (query.Length == 0)
        {
            ShowSearchResults = false;
            return;
        }

        var exact = _products.GetByBarcode(query);
        if (exact is not null)
        {
            ShowSearchResults = false;
            return;
        }

        foreach (var product in _products.Search(query, 8)) SearchResults.Add(product);
        SelectedSearchResult = SearchResults.FirstOrDefault();
        ShowSearchResults = SearchResults.Count > 0;
    }

    public void SubmitScan()
    {
        var text = (ScanText ?? "").Trim();
        if (text.Length == 0 && !(ShowSearchResults && SelectedSearchResult is not null)) return;

        _searchTimer.Stop();
        if (ScaleBarcode.TryParse(text, _settings, out var scale))
        {
            var scaleProduct = _products.GetByScalePlu(scale.Plu);
            if (scaleProduct is not null)
            {
                AddScaleProduct(scaleProduct, scale);
                ScanText = "";
                ShowSearchResults = false;
                FocusScanRequested?.Invoke();
                return;
            }
        }

        // Enter from a scanner must work immediately, even before the debounce tick.
        var product = _products.GetByBarcode(text)
                      ?? (ShowSearchResults ? SelectedSearchResult : null)
                      ?? _products.Search(text, 1).FirstOrDefault();

        if (product is null)
        {
            Status = $"Barang \"{text}\" tidak ditemukan.";
            _dialogs.Info($"Barang dengan barcode/nama \"{text}\" tidak ditemukan.\n\n" +
                          "Tambahkan produk terlebih dahulu di menu Produk atau impor dari Excel.",
                "Barang Tidak Ditemukan");
            ScanText = "";
            FocusScanRequested?.Invoke();
            return;
        }

        AddProduct(product);
        ScanText = "";
        ShowSearchResults = false;
        FocusScanRequested?.Invoke();
    }

    private void AddScaleProduct(Product product, ScaleBarcodeData scale)
    {
        var kgPricing = scale.IsWeight && ScaleBarcode.IsKgPricing(_settings.Get(ScaleBarcode.PricePerSetting, "gram"));
        // Per-kg pricing: one line per label whose price covers the weighed grams.
        var grams = scale.IsWeight ? scale.Value : 1;
        var qty = kgPricing ? 1 : grams;
        var price = kgPricing ? ScaleBarcode.WeightLinePrice(grams, product.SellPrice)
            : scale.IsWeight ? product.SellPrice : scale.Value;
        if (qty <= 0 || price <= 0)
        {
            Status = $"Barcode timbangan untuk \"{product.Name}\" tidak valid.";
            return;
        }

        long? scaleGrams = kgPricing ? grams : null;
        if (!scale.IsWeight && ScaleBarcode.IsGramUnit(product.Unit))
        {
            // Label with a fixed price on a gram-based product: deduct the grams that price buys.
            grams = ScaleBarcode.GramsForPrice(price, product.SellPrice,
                ScaleBarcode.IsKgPricing(_settings.Get(ScaleBarcode.PricePerSetting, "gram")));
            if (grams <= 0)
            {
                Status = $"Barcode timbangan untuk \"{product.Name}\" tidak valid.";
                return;
            }
            if (grams > 1) scaleGrams = grams;
        }

        var inCart = Items.Where(i => i.Product.Id == product.Id).Sum(i => checked(i.Qty * i.UnitFactor));
        if (checked(inCart + grams) > CartItem.Available(product))
        {
            Status = $"Stok \"{product.Name}\" tidak cukup untuk barcode timbangan ini.";
            _dialogs.Info($"Stok \"{product.Name}\" tidak cukup untuk jumlah timbangan ini.", "Stok Tidak Cukup");
            return;
        }

        var item = new CartItem(product, this, price, qty, scaleGrams);
        Items.Add(item);
        SelectedItem = item;
        Recalculate();
        Status = scale.IsWeight
            ? $"{product.Name} · {grams:N0} g" + (kgPricing ? $" · {Money.Format(price)}" : "")
            : $"{product.Name} · {Money.Format(price)}" + (scaleGrams.HasValue ? $" · {grams:N0} g" : "");
    }

    public void AddProduct(Product product)
    {
        if (CartItem.Available(product) < (product.SaleUnit?.Factor ?? 1))
        {
            Status = $"Stok \"{product.Name}\" habis.";
            _dialogs.Info($"Stok \"{product.Name}\" sedang habis.", "Stok Habis");
            return;
        }

        var factor = product.SaleUnit?.Factor ?? 1;
        var inCart = Items.Where(i => i.Product.Id == product.Id).Sum(i => checked(i.Qty * i.UnitFactor));
        if (checked(inCart + factor) > CartItem.Available(product)) { Status = "Jumlah dalam keranjang melebihi stok dasar tersedia."; return; }
        var existing = Items.FirstOrDefault(i => i.Product.Id == product.Id && i.Product.SaleUnit?.Id == product.SaleUnit?.Id);
        if (existing is not null)
        {
            if (existing.Qty >= CartItem.Available(product) / factor)
            {
                Status = $"Jumlah \"{product.Name}\" sudah mencapai stok tersedia.";
                return;
            }
            existing.Qty++;
            SelectedItem = existing;
        }
        else
        {
            var item = new CartItem(product, this);
            Items.Add(item);
            SelectedItem = item;
        }

        Status = $"{product.Name} ditambahkan.";
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        Recalculate();
    }

    private void RemoveSelected()
    {
        if (SelectedItem is null) return;
        Items.Remove(SelectedItem);
        SelectedItem = Items.LastOrDefault();
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        Recalculate();
    }

    private void ConfirmClearCart()
    {
        if (_dialogs.Confirm($"Hapus semua barang di keranjang ({Items.Count} baris)?")) ClearCart();
    }

    private bool _draftReady;
    private string? _savedDraft = "";

    /// <summary>Menulis keranjang berjalan ke database setiap kali isinya berubah.</summary>
    private void SaveDraft()
    {
        if (!_draftReady) return;
        try
        {
            var payload = Items.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(new HeldCart
            {
                Id = _heldCartId ?? 0, Revision = _heldCartRevision, Label = _heldCartLabel,
                MemberId = SelectedMember?.Id, TransactionDiscount = TransactionDiscount,
                DiscountLabel = TransactionDiscountLabel, PointsToRedeem = PointsToRedeem,
                Items = Items.Select(i => i.ToLine()).ToList()
            });
            if (payload == _savedDraft) return;
            new CartDraftRepository().Save(payload);
            _savedDraft = payload;
        }
        catch (Exception ex) { AppLog.Error("cart", "Keranjang berjalan gagal disimpan", ex); }
    }

    /// <summary>Melanjutkan keranjang yang tertinggal; barang yang tidak bisa dijual lagi dilewati.</summary>
    private void RestoreDraft()
    {
        try
        {
            var cart = new CartDraftRepository().Load();
            if (cart is null) return;
            var skipped = 0;
            foreach (var line in cart.Items)
            {
                var product = _products.GetById(line.ProductId);
                var unit = line.UnitId is long unitId ? new ProductUnitRepository().Get(unitId) : null;
                if (product is not { IsActive: true } || line.Qty <= 0 ||
                    line.UnitId.HasValue && (unit is not { IsActive: true } || unit.ProductId != product.Id))
                { skipped++; continue; }
                product.SaleUnit = unit;
                var item = new CartItem(product, this, line.FixedPrice, line.Qty, line.ScaleGrams);
                Items.Add(item);
                item.DiscountAmount = line.Discount;
            }
            var member = cart.MemberId is long memberId ? _members.GetById(memberId) : null;
            SelectedMember = member is { IsActive: true } ? member : null;
            TransactionDiscount = cart.TransactionDiscount; TransactionDiscountLabel = cart.DiscountLabel;
            _pointsToRedeem = cart.PointsToRedeem;
            if (cart.Id > 0 && Items.Count > 0) { _heldCartId = cart.Id; _heldCartRevision = cart.Revision; _heldCartLabel = cart.Label; }
            SelectedItem = Items.FirstOrDefault();
            Recalculate();
            Status = "Keranjang sebelumnya dipulihkan. Periksa barang dan total sebelum membayar." +
                (skipped > 0 ? $" {skipped} baris dilewati karena produk/satuan sudah tidak aktif." : "");
            _draftReady = true;
            SaveDraft();
        }
        catch (Exception ex) { AppLog.Error("cart", "Keranjang berjalan gagal dipulihkan", ex); }
        finally { _draftReady = true; }
    }

    public void ClearCart()
    {
        _heldCartId = null; _heldCartRevision = 0; _heldCartLabel = "";
        Items.Clear();
        SelectedItem = null;
        TransactionDiscount = 0;
        TransactionDiscountLabel = "";
        MemberDiscount = 0;
        _pointsToRedeem = 0;
        SelectedMember = null;
        MemberLookupText = "";
        CashReceived = 0;
        Status = "Keranjang dikosongkan.";
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        Recalculate();
        FocusScanRequested?.Invoke();
    }

    private void ChooseUnit()
    {
        if (SelectedItem is null) return;
        try {
            if (!CommitCart()) return;
            var original = SelectedItem;
            if (original.IsScalePrice) throw new InvalidOperationException("Barang timbangan tidak dapat diganti satuannya. Hapus lalu scan ulang.");
            var product = _products.GetById(SelectedItem.Product.Id) ?? throw new InvalidOperationException("Produk tidak ditemukan.");
            if (!product.IsActive) throw new InvalidOperationException("Produk sudah nonaktif.");
            var unit = Views.ProductUnitsDialog.Pick(product); if (unit is null) return;
            product.SaleUnit = unit.Id == 0 ? null : unit;
            var merged = Items.FirstOrDefault(i => i != original && i.Product.Id == product.Id && i.Product.SaleUnit?.Id == product.SaleUnit?.Id);
            var qty = checked(original.Qty + (merged?.Qty ?? 0));
            var otherQty = Items.Where(i => i != original && i != merged && i.Product.Id == product.Id).Sum(i => checked(i.Qty * i.UnitFactor));
            if (checked(otherQty + qty * unit.Factor) > CartItem.Available(product))
                throw new InvalidOperationException($"Stok tidak cukup untuk {qty:N0} {unit.Name}. Tersedia {product.Stock:N0} {product.Unit}.");
            var replacement = new CartItem(product, this) { Qty=qty, DiscountAmount=checked(original.DiscountAmount + (merged?.DiscountAmount ?? 0)) };
            if (merged is not null) Items.Remove(merged);
            Items[Items.IndexOf(original)] = replacement; SelectedItem=replacement; Recalculate();
            Status = $"Satuan diubah menjadi {unit.Name}. Periksa jumlah dan total sebelum membayar.";
        } catch(Exception ex) { _dialogs.Error(ex.Message, "Pilih satuan"); }
    }

    private void SaveCart()
    {
        try
        {
            if (!CommitCart()) return;
            if (Items.Any(i => i.IsScalePrice))
                throw new InvalidOperationException("Keranjang berisi barang timbangan (harga dari barcode) dan tidak dapat disimpan. Selesaikan transaksi atau hapus barang timbangan terlebih dahulu.");
            var label = Views.TradingDialog.AskText("Simpan keranjang", "Nama pelanggan / penanda keranjang", string.IsNullOrEmpty(_heldCartLabel) ? $"Keranjang {DateTime.Now:HH:mm}" : _heldCartLabel);
            if (label is null) return;
            new HeldCartRepository().Save(new HeldCart {
                Id = _heldCartId ?? 0, Revision = _heldCartRevision, Label = label,
                MemberId = SelectedMember?.Id, TransactionDiscount = TransactionDiscount,
                DiscountLabel = TransactionDiscountLabel, PointsToRedeem = PointsToRedeem,
                Items = Items.Select(i => new HeldCartLine(i.Product.Id, i.Product.SaleUnit?.Id, i.Qty, i.DiscountAmount)).ToList()
            });
            ClearCart(); Status = $"Keranjang {label} tersimpan. Kasir siap untuk pelanggan berikutnya.";
        }
        catch(Exception ex) { _dialogs.Error(ex.Message, "Simpan keranjang"); }
    }

    private void ResumeCart()
    {
        var loading = false;
        try
        {
            if (Items.Count > 0) return;
            var cart = Views.TradingDialog.PickCart(); if (cart is null) return;
            var rows = new List<CartItem>();
            foreach (var line in cart.Items)
            {
                var product = _products.GetById(line.ProductId);
                if (product is null || !product.IsActive) throw new InvalidOperationException("Keranjang berisi produk nonaktif/hilang. Aktifkan kembali produk atau hapus keranjang tersimpan.");
                if (line.UnitId.HasValue)
                    product.SaleUnit = new ProductUnitRepository().Get(line.UnitId.Value)
                        ?? throw new InvalidOperationException($"Satuan {product.Name} tidak tersedia.");
                if (line.Qty <= 0 || line.Discount < 0 || product.SaleUnit is not null && product.SaleUnit.ProductId != product.Id)
                    throw new InvalidOperationException("Data jumlah/satuan keranjang tidak sesuai.");
                if (product.SaleUnit is { IsActive: false }) throw new InvalidOperationException($"Satuan {product.Name} sudah nonaktif. Aktifkan kembali untuk melanjutkan keranjang.");
                rows.Add(new CartItem(product, this) { Qty = line.Qty, DiscountAmount = line.Discount });
            }
            var member = cart.MemberId.HasValue ? _members.GetById(cart.MemberId.Value) : null;
            Refresh();
            loading = true;
            foreach (var row in rows) Items.Add(row);
            SelectedMember = member is { IsActive: true } ? member : null;
            TransactionDiscount = cart.TransactionDiscount; TransactionDiscountLabel = cart.DiscountLabel;
            _pointsToRedeem = cart.PointsToRedeem;
            _heldCartId = cart.Id; _heldCartRevision = cart.Revision; _heldCartLabel = cart.Label;
            SelectedItem = Items.FirstOrDefault(); CashReceived = 0;
            OnPropertyChanged(nameof(HasItems)); OnPropertyChanged(nameof(HasNoItems)); Recalculate();
            Status = $"Keranjang {cart.Label} dilanjutkan dengan harga dan aturan poin terkini. Periksa jumlah, diskon, member, dan total sebelum bayar.";
            FocusScanRequested?.Invoke();
        }
        catch(Exception ex) { if (loading) ClearCart(); _dialogs.Error(ex.Message, "Lanjutkan keranjang"); }
    }

    private void DiscountItem()
    {
        if (SelectedItem is null) return;
        var input = _dialogs.AskDiscount("Diskon Barang", SelectedItem.Name);
        if (input is null) return;

        var amount = input.IsPercent
            ? Money.Round(SelectedItem.Gross * (decimal)input.Value / 100m)
            : input.Value;
        SelectedItem.DiscountAmount = amount;
        Status = $"Diskon \"{SelectedItem.Name}\" diterapkan.";
    }

    private void DiscountTransaction()
    {
        var input = _dialogs.AskDiscount("Diskon Transaksi", "Seluruh transaksi");
        if (input is null) return;

        var baseAmount = Items.Sum(i => i.LineTotal);
        var amount = input.IsPercent
            ? Money.Round(baseAmount * (decimal)input.Value / 100m)
            : input.Value;
        TransactionDiscount = Math.Min(amount, baseAmount);
        TransactionDiscountLabel = input.IsPercent
            ? $"Diskon {input.Value:N0}%"
            : $"Diskon {Money.Format(amount)}";
        Recalculate();
    }

    private void ClearTransactionDiscount()
    {
        TransactionDiscount = 0;
        TransactionDiscountLabel = "";
        Recalculate();
    }

    public void Recalculate()
    {
        foreach (var item in Items) item.RefreshPrice(SelectedMember is not null);
        Subtotal = Items.Sum(i => i.LineTotal);
        ItemDiscountTotal = Items.Sum(i => i.DiscountAmount);
        if (TransactionDiscount > Subtotal) TransactionDiscount = Subtotal;

        var maxRedeemable = SelectedMember is null
            ? 0
            : Math.Min(Math.Max(0, SelectedMember.Points),
                Math.Max(0, Subtotal - TransactionDiscount) / _loyaltyRules.RedeemValue);
        if (_pointsToRedeem > maxRedeemable) _pointsToRedeem = maxRedeemable;
        MemberDiscount = _loyaltyRules.Discount(_pointsToRedeem);

        var baseAmount = Math.Max(0, Subtotal - TransactionDiscount - MemberDiscount);
        long tax = 0;
        long total = baseAmount;

        if (TaxEnabled && TaxRate > 0 && baseAmount > 0)
        {
            if (TaxIncluded)
            {
                tax = Money.Round(baseAmount * TaxRate / (100m + TaxRate));
                total = baseAmount;
            }
            else
            {
                tax = Money.Round(baseAmount * TaxRate / 100m);
                total = baseAmount + tax;
            }
        }

        TaxAmount = tax;
        ExactTotal = total;
        ApplyRounding();

        if (!IsCash) CashReceived = Total;

        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(ItemDiscountTotal));
        OnPropertyChanged(nameof(TaxAmount));
        OnPropertyChanged(nameof(CheckoutHint));
        OnPropertyChanged(nameof(MemberDiscount));
        OnPropertyChanged(nameof(PointsToRedeem));
        OnPropertyChanged(nameof(RedeemLabel));
        OnPropertyChanged(nameof(Change));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasNoItems));
        OnPropertyChanged(nameof(IsCash));
        OnPropertyChanged(nameof(IsQris));
        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(TaxEnabled));
        OnPropertyChanged(nameof(TaxRate));
        OnPropertyChanged(nameof(TaxIncluded));
        OnPropertyChanged(nameof(TaxLabel));
        OnPropertyChanged(nameof(TransactionDiscountLabel));

        if (IsQris) BuildQris();
        SaveDraft();
    }

    private void BuildQris()
    {
        QrisImage = null;
        var payload = _settings.QrisPayload;
        if (string.IsNullOrWhiteSpace(payload))
        {
            QrisMessage = "QRIS belum diatur. Atur di menu Pengaturan.";
            return;
        }

        if (Total <= 0)
        {
            QrisMessage = "Tambahkan barang terlebih dahulu.";
            return;
        }

        var modified = QrisService.BuildWithAmount(payload, Total);
        if (modified is null)
        {
            QrisMessage = "QRIS tidak dapat dibuat. Gunakan QRIS asli dan minta pelanggan memasukkan nominal.";
            return;
        }

        try
        {
            QrisImage = UiImages.FromPng(QrisService.GeneratePng(modified, 7));
            QrisMessage = $"Scan QRIS untuk membayar {Money.Format(Total)}.";
        }
        catch (Exception ex)
        {
            QrisMessage = "Gagal membuat QR: " + ex.Message;
        }
    }

    private void SetQuickCash(object? parameter)
    {
        if (parameter is null) return;
        var text = parameter.ToString() ?? "";
        if (text == "exact")
        {
            CashReceived = Total;
            return;
        }
        if (Money.TryParse(text, out var value)) CashReceived = value;
    }

    private bool CanCheckout() => Items.Count > 0 && Total > 0;

    private void OpenPayment()
    {
        if (CommitCart() && CanCheckout()) PaymentRequested?.Invoke();
    }

    private void Checkout()
    {
        if (!CommitCart()) return;
        if (Items.Count == 0)
        {
            _dialogs.Info("Keranjang masih kosong.", "Transaksi");
            return;
        }

        if (IsCash && CashReceived < Total)
        {
            _dialogs.Info($"Uang diterima {Money.Format(CashReceived)} masih kurang dari total {Money.Format(Total)}.",
                "Pembayaran");
            return;
        }

        var method = SelectedPayment?.Name ?? "Tunai";
        if (method == "Kasbon")
        {
            if (SelectedMember is null || SelectedMember.CreditLimit <= 0) { _dialogs.Info("Pilih member dengan batas kasbon.", "Kasbon"); return; }
            if (Total > SelectedMember.CreditAvailable)
            {
                _dialogs.Info($"Melebihi sisa batas kasbon {Money.Format(SelectedMember.CreditAvailable)}. Kurangi belanja atau minta pelunasan.", "Kasbon");
                return;
            }
            if (!_dialogs.Confirm($"Catat {Money.Format(Total)} sebagai utang kasbon {SelectedMember.Name}?", "Kasbon")) return;
        }
        if (method == "QRIS" && string.IsNullOrWhiteSpace(_settings.QrisPayload))
        {
            if (!_dialogs.Confirm("QRIS belum diatur. Tetap catat pembayaran QRIS secara manual?",
                    "Pembayaran QRIS")) return;
        }

        if (method == "Transfer" && SelectedAccount is null)
        {
            _dialogs.Info("Pilih rekening tujuan transfer.", "Pembayaran");
            return;
        }

        var detail = method switch
        {
            "QRIS" => "QRIS (dikonfirmasi manual)",
            "Kasbon" => $"Kasbon {SelectedMember?.Name}",
            "Transfer" => SelectedAccount is null
                ? "Transfer (dikonfirmasi manual)"
                : $"{SelectedAccount.Bank} {SelectedAccount.AccountNumber} a.n. {SelectedAccount.AccountName}",
            _ => "Tunai"
        };

        var payments = new List<SalePayment>
        {
            new()
            {
                Method = method,
                Amount = method == "Tunai" ? CashReceived : Total,
                Detail = detail
            }
        };
        CompleteSale(payments, method == "Tunai" ? Change : 0, Rounding);
    }

    private void SplitPayment()
    {
        if (!CommitCart()) return;
        if (Items.Count == 0)
        {
            _dialogs.Info("Keranjang masih kosong.", "Transaksi");
            return;
        }

        var dialog = new Views.SplitPaymentDialog(ExactTotal, _settings, SelectedMember)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() != true) return;

        var payments = dialog.Payments;
        var paid = payments.Sum(p => p.Amount);
        if (paid < ExactTotal)
        {
            _dialogs.Info($"Pembayaran {Money.Format(paid)} masih kurang dari total {Money.Format(ExactTotal)}.",
                "Pembayaran");
            return;
        }

        var method = payments.Count == 1 ? payments[0].Method : "Campuran";
        var detail = string.Join(" + ", payments.Select(p => $"{p.Method} {p.Amount:N0}"));
        CompleteSale(payments, Math.Max(0, paid - ExactTotal), rounding: 0);
    }

    private void CompleteSale(List<SalePayment> payments, long change, long rounding)
    {
        try
        {
            var method = payments.Count == 1 ? payments[0].Method : "Campuran";
            var detail = string.Join(" + ", payments.Select(p => $"{p.Method} {p.Amount:N0}"));
            var sale = new Sale
            {
                HeldCartId = _heldCartId, HeldCartRevision = _heldCartRevision,
                Subtotal = Subtotal,
                ItemDiscountTotal = ItemDiscountTotal,
                TransactionDiscount = TransactionDiscount,
                MemberDiscount = MemberDiscount,
                DiscountLabel = TransactionDiscountLabel,
                TaxRate = TaxEnabled ? TaxRate : 0,
                TaxIncluded = TaxIncluded,
                TaxAmount = TaxAmount,
                Total = ExactTotal - rounding,
                Rounding = rounding,
                PaidAmount = payments.Sum(p => p.Amount),
                ChangeAmount = change,
                PaymentMethod = method,
                PaymentDetail = detail,
                MemberId = SelectedMember?.Id,
                MemberName = SelectedMember?.Name ?? "",
                PointsEarned = SelectedMember is null ? 0 : _loyaltyRules.Earn(ExactTotal - rounding),
                PointsRedeemed = PointsToRedeem,
                LoyaltyPolicy = _loyaltyRules,
                ShiftId = _cash.GetOpenShift()?.Id,
                Note = "",
                Items = Items.Select(i => new SaleItem
                {
                    ProductId = i.Product.Id,
                    Barcode = i.Barcode,
                    Name = i.Name,
                    Qty = i.Qty,
                    UnitPrice = i.UnitPrice, IsScalePrice = i.IsScalePrice,
                    UnitId = i.Product.SaleUnit?.Id, UnitName = i.Unit, UnitFactor = i.UnitFactor,
                    UnitCost = checked(i.Product.CostPrice * i.UnitFactor),
                    DiscountAmount = i.DiscountAmount,
                    LineTotal = i.LineTotal
                }).ToList(),
                Payments = payments
            };

            using var approval = !OperatorSession.IsManager && (sale.TransactionDiscount>0 || sale.Items.Any(i=>i.DiscountAmount>0))
                ? _dialogs.ApproveAction("discount-checkout",$"Sahkan diskon transaksi. Total akhir {Money.Format(sale.Total)}; diskon manual {Money.Format(sale.TransactionDiscount + sale.Items.Sum(i=>i.DiscountAmount))}.") : null;
            if(!OperatorSession.IsManager && (sale.TransactionDiscount>0 || sale.Items.Any(i=>i.DiscountAmount>0)) && approval is null) return;
            _sales.CreateSale(sale);
            var drawerError = sale.Payments.Any(p => p.Method == "Tunai" && p.Amount > 0) ? _dialogs.OpenDrawerForSale() : null;
            ClearCart();
            SaleCompleted?.Invoke();
            Status = $"Transaksi {sale.Number} berhasil. Kembalian {Money.Format(sale.ChangeAmount)}." + (drawerError is null ? "" : " " + drawerError);
            _dialogs.ShowPaymentSuccess(sale);
            FocusScanRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message, "Transaksi Gagal");
        }
    }

    private void FindMember()
    {
        var text = (MemberLookupText ?? "").Trim();
        if (text.Length == 0)
        {
            _dialogs.Info("Masukkan kode atau nomor telepon member.", "Member");
            return;
        }

        var member = _members.GetByCodeOrPhone(text);
        if (member is null)
        {
            _dialogs.Info("Member tidak ditemukan.", "Member");
            return;
        }

        SelectedMember = member;
        MemberLookupText = "";
    }

    private void ClearMember()
    {
        SelectedMember = null;
        MemberLookupText = "";
        PointsToRedeem = 0;
    }

    private void RedeemPoints()
    {
        if (SelectedMember is null) return;
        if (PointsToRedeem > 0)
        {
            PointsToRedeem = 0;
            Status = "Penukaran poin dibatalkan.";
            return;
        }

        var max = Math.Min(Math.Max(0, SelectedMember.Points),
            Math.Max(0, Subtotal - TransactionDiscount) / _loyaltyRules.RedeemValue);
        if (max <= 0)
        {
            _dialogs.Info("Poin member tidak cukup untuk ditukar pada transaksi ini.", "Poin Member");
            return;
        }

        if (!_dialogs.Confirm(
                $"Tukar {max:N0} poin menjadi potongan {Money.Format(_loyaltyRules.Discount(max))}?",
                "Tukar Poin")) return;
        PointsToRedeem = max;
        Status = $"Poin ditukar: {Money.Format(_loyaltyRules.Discount(max))}.";
    }
}
