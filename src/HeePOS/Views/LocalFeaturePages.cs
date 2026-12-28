using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

/// <summary>Halaman operasional lokal (voucher/gift card/tier, lokasi stok, kedaluwarsa, data, sinkronisasi LAN).</summary>
internal static partial class LocalFeaturePages
{
    private static Window Owner => AppWindows.Owner!;
    private static bool RequireManager(ViewModels.DialogService dialogs) => dialogs.RequireManager();
    private static bool RequireOwner(ViewModels.DialogService dialogs) => dialogs.RequireOwner();
}
