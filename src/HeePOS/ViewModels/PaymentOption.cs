using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.ViewModels;

public sealed class PaymentOption
{
    public string Name { get; init; } = "";
    public bool IsEnabled { get; init; }
}
