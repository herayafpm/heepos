using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

/// <summary>Satu baris penerimaan: <paramref name="Packs"/> kemasan berisi <paramref name="Factor"/> satuan dasar.</summary>
public sealed record GoodsReceiptLine(long ProductId, long? UnitId, long Factor, long Packs, long PackCost, DateTime? Expiry);
