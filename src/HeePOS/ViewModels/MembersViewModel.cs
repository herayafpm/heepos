using System.Collections.ObjectModel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

public sealed class MembersViewModel : ObservableObject, IRefreshable
{
    private readonly MemberRepository _members;
    private readonly DialogService _dialogs;
    private readonly ReceiptService? _receipt;
    private string _searchText = "";
    private bool _includeInactive;
    private Member? _selectedMember;
    private string _status = "";

    public MembersViewModel(MemberRepository members, DialogService dialogs, ReceiptService? receipt = null)
    {
        _receipt = receipt;
        _members = members;
        _dialogs = dialogs;
        PointHistoryCommand = new RelayCommand(PointHistory, () => SelectedMember is not null);
        RulesCommand = new RelayCommand(Rules);
        CreditLimitCommand = new RelayCommand(() => RunCredit("Batas kasbon", m => MemberCreditDialogs.SetLimit(m, _credit), owner: true), () => SelectedMember is not null);
        CreditPaymentCommand = new RelayCommand(() => RunCredit("Pembayaran kasbon", ReceiveAndOfferReceipt), () => SelectedMember is not null);
        CreditHistoryCommand = new RelayCommand(() => RunCredit("Riwayat kasbon", m => { MemberCreditDialogs.History(m, _credit); return false; }), () => SelectedMember is not null);
        CreditReminderCommand = new RelayCommand(SendReminder, () => SelectedMember is { CreditBalance: > 0 });
        CreditAdjustCommand = new RelayCommand(() => RunCredit("Koreksi kasbon", m => MemberCreditDialogs.Adjust(m, _credit), owner: true), () => SelectedMember is not null);
        RefreshCommand = new RelayCommand(Refresh);
        NewCommand = new RelayCommand(NewMember);
        EditCommand = new RelayCommand(EditMember, () => SelectedMember is not null);
        ToggleActiveCommand = new RelayCommand(ToggleActive, () => SelectedMember is not null);
        Refresh();
    }

    public ObservableCollection<Member> Members { get; } = new();
    public RelayCommand PointHistoryCommand { get; }
    public RelayCommand RulesCommand { get; }
    public RelayCommand CreditLimitCommand { get; }
    public RelayCommand CreditPaymentCommand { get; }
    public RelayCommand CreditHistoryCommand { get; }
    public RelayCommand CreditAdjustCommand { get; }
    public RelayCommand CreditReminderCommand { get; }
    private void SendReminder()
    {
        if (SelectedMember is null) return;
        var balance = _credit.GetBalance(SelectedMember.Id);
        if (balance <= 0) { _dialogs.Info("Member ini tidak memiliki utang kasbon.", "Pengingat"); return; }
        var link = CreditReminder.BuildLink(SelectedMember.Phone,
            CreditReminder.BuildMessage(new SettingsRepository().StoreName, SelectedMember.Name, balance));
        if (link is null) { _dialogs.Info("Nomor telepon member belum diisi atau tidak valid.", "Pengingat"); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true }); }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Pengingat"); }
    }
    private readonly MemberCreditRepository _credit = new();
    private bool ReceiveAndOfferReceipt(Member member)
    {
        var before = _credit.GetBalance(member.Id);
        if (!MemberCreditDialogs.ReceivePayment(member, _credit)) return false;
        var after = _credit.GetBalance(member.Id);
        var last = _credit.GetEntries(member.Id, 0, 1).FirstOrDefault(e => e.Kind == "Pembayaran");
        if (_receipt is not null && last is not null && _dialogs.Confirm("Pembayaran kasbon dicatat. Cetak bukti pembayaran?", "Kasbon"))
        {
            var body = string.Join(Environment.NewLine,
                $"Member: {member.Name} ({member.Code})",
                $"Tanggal: {last.CreatedAt:dd/MM/yyyy HH:mm}",
                $"Dibayar: {Money.Format(-last.Amount)} ({last.Method})",
                last.Reference.Length > 0 ? $"Referensi: {last.Reference}" : "",
                $"Utang sebelumnya: {Money.Format(before)}",
                $"Sisa utang: {Money.Format(Math.Max(0, after))}",
                $"Petugas: {last.OperatorName}");
            _receipt.PrintReport("BUKTI PEMBAYARAN KASBON", body);
        }
        return true;
    }

    private void RunCredit(string title, Func<Member, bool> action, bool owner = false)
    {
        if (SelectedMember is null) return;
        if (owner && !_dialogs.RequireManager()) return;
        try
        {
            var id = SelectedMember.Id;
            if (action(SelectedMember)) { Refresh(); SelectedMember = Members.FirstOrDefault(m => m.Id == id); }
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, title); }
    }
    private void PointHistory()
    {
        if (SelectedMember is null) return;
        try { new MemberPointsWindow(SelectedMember) { Owner = AppWindows.Owner }.ShowDialog(); }
        catch(Exception ex) { _dialogs.Error(ex.Message, "Riwayat poin"); }
    }
    private void Rules()
    {
        if (!_dialogs.RequireOwner()) return;
        try { new LoyaltyRulesWindow(new SettingsRepository()) { Owner = AppWindows.Owner }.ShowDialog(); }
        catch(Exception ex) { _dialogs.Error(ex.Message, "Aturan poin"); }
    }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand NewCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand ToggleActiveCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) Refresh(); }
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set { if (Set(ref _includeInactive, value)) Refresh(); }
    }

    public Member? SelectedMember { get => _selectedMember; set => Set(ref _selectedMember, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string ToggleLabel => SelectedMember is { IsActive: false } ? "Aktifkan" : "Nonaktifkan";

    public void Refresh()
    {
        var selectedId = SelectedMember?.Id ?? 0;
        Members.Clear();
        var query = (SearchText ?? "").Trim();
        var list = query.Length == 0 ? _members.GetAll(IncludeInactive) : _members.Search(query);
        if (IncludeInactive && query.Length > 0)
        {
            var all = _members.GetAll(true);
            list = all.Where(m => m.Code.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                  m.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                  m.Phone.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        foreach (var member in list) Members.Add(member);
        SelectedMember = Members.FirstOrDefault(m => m.Id == selectedId);
        Status = $"{Members.Count:N0} member.";
        OnPropertyChanged(nameof(ToggleLabel));
    }

    private void NewMember()
    {
        var dialog = new MemberEditorDialog(null, _members)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() == true) Refresh();
    }

    private void EditMember()
    {
        if (SelectedMember is null) return;
        var dialog = new MemberEditorDialog(SelectedMember, _members)
        {
            Owner = AppWindows.Owner
        };
        if (dialog.ShowDialog() == true) Refresh();
    }

    private void ToggleActive()
    {
        if (SelectedMember is null) return;
        var activate = !SelectedMember.IsActive;
        if (!_dialogs.Confirm(
                $"{(activate ? "Aktifkan" : "Nonaktifkan")} member {SelectedMember.Name}?",
                "Member")) return;

        try
        {
            _members.SetActive(SelectedMember.Id, activate);
            Refresh();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message, "Member"); }
    }
}
