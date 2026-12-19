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
    private string _searchText = "";
    private bool _includeInactive;
    private Member? _selectedMember;
    private string _status = "";

    public MembersViewModel(MemberRepository members, DialogService dialogs)
    {
        _members = members;
        _dialogs = dialogs;
        PointHistoryCommand = new RelayCommand(PointHistory, () => SelectedMember is not null);
        RulesCommand = new RelayCommand(Rules);
        CreditLimitCommand = new RelayCommand(() => RunCredit("Batas kasbon", m => MemberCreditDialogs.SetLimit(m, _credit), owner: true), () => SelectedMember is not null);
        CreditPaymentCommand = new RelayCommand(() => RunCredit("Pembayaran kasbon", m => MemberCreditDialogs.ReceivePayment(m, _credit)), () => SelectedMember is not null);
        CreditHistoryCommand = new RelayCommand(() => RunCredit("Riwayat kasbon", m => { MemberCreditDialogs.History(m, _credit); return false; }), () => SelectedMember is not null);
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
    private readonly MemberCreditRepository _credit = new();
    private void RunCredit(string title, Func<Member, bool> action, bool owner = false)
    {
        if (SelectedMember is null) return;
        if (owner && !_dialogs.RequireOwner()) return;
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
        try { new MemberPointsWindow(SelectedMember) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog(); }
        catch(Exception ex) { _dialogs.Error(ex.Message, "Riwayat poin"); }
    }
    private void Rules()
    {
        if (!_dialogs.RequireOwner()) return;
        try { new LoyaltyRulesWindow(new SettingsRepository()) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog(); }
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
        Status = $"{Members.Count:N0} member.";
        OnPropertyChanged(nameof(ToggleLabel));
    }

    private void NewMember()
    {
        var dialog = new MemberEditorDialog(null, _members)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true) Refresh();
    }

    private void EditMember()
    {
        if (SelectedMember is null) return;
        var dialog = new MemberEditorDialog(SelectedMember, _members)
        {
            Owner = System.Windows.Application.Current.MainWindow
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
