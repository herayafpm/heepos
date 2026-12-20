using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

internal static class RetailDialogs
{
    internal static bool FirstOwner(Window owner)
    {
        HintBox username = null!, name = null!;
        PasswordBox password = null!, confirm = null!;
        AuthPage page = null!;
        page = new AuthPage("Buat akun pemilik",
            "Belum ada akun operator. Buat akun Pemilik pertama untuk mengunci akses tindakan sensitif. Kasir dapat ditambahkan setelahnya di Pengaturan → Keamanan.",
            "Buat akun", () =>
            {
                var secret = password.Password;
                if (secret != confirm.Password)
                    throw new InvalidOperationException("Kata sandi dan ulangi kata sandi tidak sama.");
                OperatorSession.Save(new OperatorAccount(0, username.Text, name.Text, "Pemilik", true), secret);
                if (!OperatorSession.Login(username.Text, secret))
                    throw new InvalidOperationException("Akun dibuat tetapi login gagal. Tutup aplikasi lalu masuk kembali.");
                page.DialogResult = true;
            });
        username = page.Field("Username", new HintBox { Hint = "Contoh: pemilik", MaxLength = 50 });
        name = page.Field("Nama pemilik", new HintBox { Hint = "Nama lengkap pemilik", MaxLength = 100 });
        password = page.Field("Kata sandi (minimal 8 karakter)", HintPassword.Create("Minimal 8 karakter"));
        confirm = page.Field("Ulangi kata sandi", HintPassword.Create("Ketik ulang kata sandi"));
        return ShowPage(owner, page);
    }

    internal static bool Login(Window owner)
    {
        HintBox user = null!;
        PasswordBox password = null!;
        AuthPage page = null!;
        page = new AuthPage("Masuk operator", "Masukkan akun Anda untuk mulai memakai kasir.", "Masuk", () =>
        {
            if (!OperatorSession.Login(user.Text, password.Password))
                throw new InvalidOperationException("Username atau kata sandi salah.");
            page.DialogResult = true;
        });
        user = page.Field("Username", new HintBox { Hint = "Username", MaxLength = 50 });
        password = page.Field("Kata sandi", HintPassword.Create("Kata sandi"));
        return ShowPage(owner, page);
    }

    // Jendela utama disembunyikan selama halaman masuk tampil; bila batal, aplikasi ditutup
    // tanpa bertanya lagi karena sudah dikonfirmasi di halaman masuk.
    private static bool ShowPage(Window owner, AuthPage page)
    {
        var wasVisible = owner.IsVisible;
        if (wasVisible) owner.Hide();
        var signedIn = page.ShowDialog() == true;
        if (!signedIn) App.SkipClosePrompt = true;
        else if (wasVisible) owner.Show();
        return signedIn;
    }

    internal static void Accounts(Window owner)
    {
        var d=new TradingDialog("Akun operator",760,570){Owner=owner};
        d.Hint("Pemilik hanya satu. Admin mengelola barang, stok, pembelian, member, laporan, persetujuan, dan akun Kasir. Kasir menjual, mencetak label, dan mengakses riwayat serta kas. Kata sandi minimal 8 karakter.");
        var list=d.Field("Akun",new ListBox{Height=240,DisplayMemberPath="Label"});
        void Load()=>list.ItemsSource=OperatorSession.Accounts(); Load();
        void Edit(OperatorAccount? account)
        {
            if(account is not null && account.Role!="Kasir" && !OperatorSession.IsOwner) throw new InvalidOperationException("Admin hanya dapat mengelola akun Kasir.");
            var e=new TradingDialog(account is null?"Tambah akun":"Ubah akun",520,570){Owner=d};
            var username=e.Field("Username",new HintBox { Hint = "Contoh: kasir1",Text=account?.Username??"",MaxLength=50});
            var name=e.Field("Nama",new HintBox { Hint = "Nama lengkap kasir",Text=account?.Name??"",MaxLength=100});
            var role=e.Field("Peran",new ComboBox{ItemsSource=Roles(account),SelectedItem=account?.Role??(OperatorSession.Configured?"Kasir":"Pemilik")});
            var password=e.Field("Kata sandi (kosong = tetap untuk akun lama)",HintPassword.Create("Minimal 8 karakter"));
            var active=e.Field("Status",new CheckBox{Content="Aktif",IsChecked=account?.Active??true});
            e.Action("Simpan",()=>{OperatorSession.Save(new(account?.Id??0,username.Text,name.Text,(string)role.SelectedItem,active.IsChecked==true),password.Password);e.DialogResult=true;});
            if(e.ShowDialog()==true) Load();
        }
        d.Action("Tambah",()=>Edit(null));d.Action("Ubah / Reset sandi",()=>{if(list.SelectedItem is OperatorAccount a) Edit(a);});
        d.Action("Laporan kasir",()=>OperatorReport(d));
        d.Action("Tutup",()=>d.Close());d.ShowDialog();
    }
    // Pemilik hanya satu dan perannya tetap; Admin hanya boleh mengelola Kasir.
    private static string[] Roles(OperatorAccount? account)
    {
        if (!OperatorSession.Configured || account?.Role == "Pemilik") return ["Pemilik"];
        return OperatorSession.IsOwner ? ["Admin", "Kasir"] : ["Kasir"];
    }
    private static void OperatorReport(Window owner)
    {
        OperatorSession.RequireManager();
        var d=new TradingDialog("Laporan penjualan per kasir",600,420){Owner=owner};
        var from=d.Field("Dari",new DatePicker{SelectedDate=DateTime.Today});
        var to=d.Field("Sampai",new DatePicker{SelectedDate=DateTime.Today});
        d.Hint("Penjualan aktif berdasarkan tanggal transaksi. Penjualan bersih setelah retur pada tanggal retur. Transaksi sebelum akun operator dibuat ditampilkan sebagai Belum tercatat.");
        d.Action("Lihat / cetak",()=>{
            if(from.SelectedDate is null||to.SelectedDate is null||to.SelectedDate<from.SelectedDate)throw new InvalidOperationException("Periode tidak valid.");
            var body=BackgroundOperationWindow.Run(d,"Memuat Laporan",(_,cancellation)=>new BusinessReportRepository().Load(from.SelectedDate.Value,to.SelectedDate.Value,true,cancellation));
            new TextReportWindow("Ringkasan per kasir", body,
                () => new ReceiptService(new SettingsRepository()).PrintReport("Penjualan per kasir", body))
                { Owner = d }.ShowDialog();
        });d.ShowDialog();
    }
    private static (ComboBox List, Action Reload) ProductPicker(FormPanel d)
    {
        var query=d.Field("Cari nama / barcode",new HintBox { Hint = "Ketik nama atau barcode produk" });
        var products=d.Field("Produk (maksimal 100 hasil)",new ComboBox{DisplayMemberPath="Name"});
        ComboBoxClear.SetIsEnabled(products,true);
        query.TextChanged+=(_,_)=>products.ItemsSource=new ProductRepository().GetAll(query:query.Text,limit:100);
        void Reload()
        {
            var selected=(products.SelectedItem as Product)?.Id;
            var items=new ProductRepository().GetAll(query:query.Text,limit:100);
            products.ItemsSource=items;
            products.SelectedItem=items.FirstOrDefault(p=>p.Id==selected);
        }
        return (products,Reload);
    }
    private sealed record UnitChoice(long? Id,string Name,string Barcode,long Price) { public override string ToString()=>Name; }
    private static ComboBox UnitPicker(FormPanel d,ComboBox products)
    {
        var units=d.Field("Satuan",new ComboBox());
        products.SelectionChanged+=(_,_)=>{
            if(products.SelectedItem is not Product p){units.ItemsSource=null;return;}
            var choices=new List<UnitChoice>{new(null,p.Unit,p.Barcode,p.SellPrice)};
            choices.AddRange(new ProductUnitRepository().GetAll(p.Id).Select(u=>new UnitChoice(u.Id,u.Name,u.Barcode,u.SellPrice)));
            units.ItemsSource=choices;units.SelectedIndex=0;
        };return units;
    }
    internal static FormPanel PricingPage(AuthService auth)
    {
        var d=new FormPanel("Harga grosir dan promo");
        d.Hint("Harga berlaku per satuan yang dipilih, menurut jumlah pada satu baris keranjang. Jika beberapa aturan berlaku, harga termurah menang; tidak dijumlahkan. Minimum 1 untuk promo biasa. Diskon manual dan poin tetap dihitung setelah harga ini.");
        var (products,reload)=ProductPicker(d);var units=UnitPicker(d,products);
        var list=d.Field("Aturan produk",new ListBox{Height=180,DisplayMemberPath="Label"});
        void Load(){list.ItemsSource=products.SelectedItem is Product p?RetailPricing.Rules(p.Id):null;}
        products.SelectionChanged+=(_,_)=>Load();
        void Edit(PriceRule? rule)
        {
            if(products.SelectedItem is not Product p||units.SelectedItem is not UnitChoice u) throw new InvalidOperationException("Pilih produk dan satuan.");
            if(auth.PinEnabled && new PinDialog(auth){Owner=AppWindows.Owner}.ShowDialog()!=true) return;
            var e=new TradingDialog("Aturan harga",560,650){Owner=AppWindows.Owner};
            e.Hint(p.Name+" · "+(rule is null?u.Name:"satuan mengikuti aturan tersimpan"));
            var title=e.Field("Nama aturan",new HintBox { Hint = "Contoh: Grosir minimal 5 dus",Text=rule?.Title??"",MaxLength=100});
            var qty=e.Field("Jumlah minimum dalam satuan ini",new HintBox { Hint = "Contoh: 5",Text=(rule?.MinQty??1).ToString()});
            var price=e.Field("Harga per satuan (rupiah, angka bulat)",MoneyInput.Enable(new HintBox { Hint = "Contoh: 45000",Text=(rule?.Price??u.Price).ToString()}));
            var start=e.Field("Mulai (inklusif)",new DatePicker{SelectedDate=rule?.Starts??DateTime.Today});
            var end=e.Field("Berakhir (inklusif)",new DatePicker{SelectedDate=rule?.Ends??DateTime.Today.AddMonths(1)});
            var member=e.Field("Pelanggan",new CheckBox{Content="Khusus member",IsChecked=rule?.MemberOnly??false});
            var active=e.Field("Status",new CheckBox{Content="Aktif",IsChecked=rule?.Active??true});
            e.Action("Simpan",()=>{
                if(!long.TryParse(qty.Text,out var q)||!Money.TryParse(price.Text,out var v)||start.SelectedDate is null||end.SelectedDate is null) throw new InvalidOperationException("Isi angka bulat dan tanggal.");
                RetailPricing.Save(new(rule?.Id??0,p.Id,rule is null?u.Id:rule.UnitId,title.Text,q,v,member.IsChecked==true,start.SelectedDate.Value,end.SelectedDate.Value,active.IsChecked==true));e.DialogResult=true;
            });if(e.ShowDialog()==true)Load();
        }
        d.Action("Tambah",()=>Edit(null));d.Action("Ubah / Nonaktifkan",()=>{if(list.SelectedItem is PriceRule r)Edit(r);});
        d.Reload=()=>{reload();Load();};
        d.MarkPrimary();
        return d;
    }
    private sealed record LabelRow(string Name,string Unit,string Barcode,long Price,int Copies)
    { public string Label=>$"{Name} · {Unit} · {Money.Format(Price)} · {Copies} label"; }
    internal static FormPanel LabelsPage()
    {
        var d=new FormPanel("Label harga / barcode");
        d.Hint("Label 62 × 35 mm pada kertas A4. Harga reguler per satuan; promo tidak dicetak. Barcode Code 128 untuk karakter ASCII yang dapat dicetak. Gunakan skala cetak 100%.");
        var (products,reload)=ProductPicker(d);var units=UnitPicker(d,products);
        var qty=d.Field("Jumlah label (1–200)",new HintBox { Hint = "1 sampai 200",Text="1"});
        var rows=new List<LabelRow>();var list=d.Field("Antrean label",new ListBox{Height=160,DisplayMemberPath="Label"});
        void Load(){list.ItemsSource=null;list.ItemsSource=rows;}
        d.Action("Tambah",()=>{
            if(products.SelectedItem is not Product p||units.SelectedItem is not UnitChoice u||!int.TryParse(qty.Text,out var n)||n<1||n>200)throw new InvalidOperationException("Pilih produk, satuan dan jumlah 1–200.");
            if(rows.Sum(x=>x.Copies)+n>1000)throw new InvalidOperationException("Maksimal 1.000 label per cetak.");
            if(u.Barcode.Length>40||u.Barcode.Any(c=>c<' '||c>'~'))throw new InvalidOperationException("Code 128 mendukung maksimal 40 karakter ASCII cetak di label ini.");
            rows.Add(new(p.Name,u.Name,u.Barcode,u.Price,n));Load();
        });
        d.Action("Hapus",()=>{if(list.SelectedItem is LabelRow row){rows.Remove(row);Load();}});
        d.Action("Pratinjau / Cetak",()=>{
            if(rows.Count==0)throw new InvalidOperationException("Tambahkan label terlebih dahulu.");
            var document=LabelDocument(rows);
            var preview=new Window{Title="Pratinjau label A4 · cetak skala 100%",Width=900,Height=700,Owner=AppWindows.Owner,Content=new DocumentViewer{Document=document}};
            preview.ShowDialog();
        });
        // Antrean dikosongkan saat halaman dibuka lagi agar harga lama tidak ikut tercetak.
        d.Reload=()=>{reload();rows.Clear();Load();};
        d.MarkPrimary();
        return d;
    }
    private static FixedDocument LabelDocument(List<LabelRow> rows)
    {
        const double mm=96.0/25.4,w=62*mm,h=35*mm;
        var doc=new FixedDocument();FixedPage? page=null;int index=0;
        foreach(var row in rows)for(int copy=0;copy<row.Copies;copy++)
        {
            if(index%21==0){page=new FixedPage{Width=210*mm,Height=297*mm,Background=Brushes.White};var pc=new PageContent();((System.Windows.Markup.IAddChild)pc).AddChild(page);doc.Pages.Add(pc);}
            var panel=new StackPanel{Width=w-16,Height=h-12,Margin=new Thickness(8,6,8,6)};
            panel.Children.Add(new TextBlock{Text=row.Name+" / "+row.Unit,FontSize=11,Height=27,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brushes.Black});
            panel.Children.Add(new TextBlock{Text=Money.Format(row.Price),FontSize=19,FontWeight=FontWeights.Bold,Foreground=Brushes.Black});
            if(row.Barcode.Length>0){
                var matrix=new ZXing.MultiFormatWriter().encode(row.Barcode,ZXing.BarcodeFormat.CODE_128,1,32);
                var canvas=new Canvas{Width=w-24,Height=30,Background=Brushes.White};
                double scale=canvas.Width/matrix.Width;
                for(int x=0;x<matrix.Width;x++)if(matrix[x,0]){var bar=new Rectangle{Width=scale+0.01,Height=30,Fill=Brushes.Black};Canvas.SetLeft(bar,x*scale);canvas.Children.Add(bar);}
                panel.Children.Add(canvas);panel.Children.Add(new TextBlock{Text=row.Barcode,FontSize=9,TextAlignment=TextAlignment.Center,Foreground=Brushes.Black});
            }
            var border=new Border{Width=w,Height=h,BorderBrush=Brushes.LightGray,BorderThickness=new Thickness(0.5),Child=panel};
            FixedPage.SetLeft(border,12*mm+(index%3)*w);FixedPage.SetTop(border,12*mm+((index%21)/3)*h);page!.Children.Add(border);index++;
        }
        return doc;
    }
}
