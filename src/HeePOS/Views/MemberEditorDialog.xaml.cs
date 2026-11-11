using System.Windows;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

public partial class MemberEditorDialog : Window
{
    private readonly MemberRepository _members;
    private readonly Member _member;

    public MemberEditorDialog(Member? member, MemberRepository members)
    {
        InitializeComponent();
        _members = members;
        _member = member ?? new Member();
        if (member is null)
        {
            CodeText.Text = "Kode member dibuat otomatis setelah disimpan.";
        }
        else
        {
            HeaderText.Text = "Ubah Member";
            CodeText.Text = $"Kode: {member.Code}";
            NameBox.Text = member.Name;
            PhoneBox.Text = member.Phone;
            EmailBox.Text = member.Email;
            AddressBox.Text = member.Address;
            NoteBox.Text = member.Note;
            PointsText.Text = $"{member.Points:N0} poin · total belanja {Money.Format(member.TotalSpend)}";
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            _member.Name = NameBox.Text.Trim();
            _member.Phone = PhoneBox.Text.Trim();
            _member.Email = EmailBox.Text.Trim();
            _member.Address = AddressBox.Text.Trim();
            _member.Note = NoteBox.Text.Trim();
            _members.Save(_member);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("member.editor", "Gagal menyimpan member", ex);
            ErrorText.Text = ex.Message;
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }
}
