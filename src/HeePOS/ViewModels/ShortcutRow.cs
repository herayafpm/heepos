using System.Text.Json;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.Views;

namespace HeePOS.ViewModels;

/// <summary>Satu baris pengaturan shortcut kasir.</summary>
public sealed class ShortcutRow(ShortcutAction action) : ObservableObject
{
    private string _gesture = Shortcuts.DefaultOf(action);
    public ShortcutAction Action => action;
    public string Label => Shortcuts.LabelOf(action);
    public string Gesture { get => _gesture; set => Set(ref _gesture, value); }
}
