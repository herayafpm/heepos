using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class DuplicateBarcodeException : Exception
{
    public DuplicateBarcodeException(string barcode)
        : base($"Barcode \"{barcode}\" sudah dipakai produk lain.") { }
}
