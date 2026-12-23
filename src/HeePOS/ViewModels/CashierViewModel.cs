using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed partial class CashierViewModel : ObservableObject, IRefreshable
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
    private string _voucherCode = "";
    private string _voucherMessage = "";
    private string _giftCardCode = "";
    private long _tierDiscount;
    private string _tierLabel = "";
    private long _voucherDiscount;
    private long _promoDiscount;
    private string _promoLabel = "";
    private int _tierPointMultiplier = 10;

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
    public int ItemCount => Items.Count;
    public long TotalQuantity => Items.Sum(i => i.Qty);
    public long TotalDiscount => ItemDiscountTotal + TransactionDiscount + MemberDiscount + TierDiscount + PromoDiscount + VoucherDiscount;
    public bool HasDiscount => TotalDiscount > 0;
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
        PointsEarnedPreview = SelectedMember is not null && Total > 0 ? _loyaltyRules.Earn(Total) * _tierPointMultiplier / 10 : 0;
        OnPropertyChanged(nameof(Rounding));
        OnPropertyChanged(nameof(HasRounding));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(PointsEarnedPreview));
        OnPropertyChanged(nameof(Change));
    }
    public long MemberDiscount { get; private set; }
    public long TierDiscount { get => _tierDiscount; private set { if (Set(ref _tierDiscount, value)) OnPropertyChanged(nameof(TierLabel)); } }
    public string TierLabel => string.IsNullOrWhiteSpace(_tierLabel) ? "" : _tierLabel;
    public long PromoDiscount { get => _promoDiscount; private set { if (Set(ref _promoDiscount, value)) OnPropertyChanged(nameof(HasPromo)); } }
    public string PromoLabel => _promoLabel;
    public bool HasPromo => PromoDiscount > 0;
    public long VoucherDiscount { get => _voucherDiscount; private set { if (Set(ref _voucherDiscount, value)) OnPropertyChanged(nameof(HasVoucher)); } }
    public bool HasVoucher => VoucherDiscount > 0;
    public string VoucherCode
    {
        get => _voucherCode;
        set { if (Set(ref _voucherCode, value)) Recalculate(); }
    }
    public string VoucherMessage { get => _voucherMessage; private set => Set(ref _voucherMessage, value); }
    public string GiftCardCode { get => _giftCardCode; set => Set(ref _giftCardCode, value); }
    public bool IsGiftCard => SelectedPayment?.Name == "Gift Card";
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
            OnPropertyChanged(nameof(IsGiftCard));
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
        if (new GiftCardRepository().GetAll().Any(g => g.Active && g.Balance > 0))
            PaymentOptions.Add(new PaymentOption { Name = "Gift Card", IsEnabled = true });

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
}
