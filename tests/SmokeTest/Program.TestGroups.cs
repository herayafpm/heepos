using HeePOS.Data;

namespace SmokeTest;

// Orkestrasi smoke test per domain. Urutan pemanggilan dipertahankan persis
// karena beberapa tes bergantung pada state database dari tes sebelumnya.
internal static partial class Program
{
    private static void RunDatabaseAndSettingsTests(SettingsRepository settings)
    {
        TestAtomicSettings(settings);
        TestBackupQuota(settings);
        TestTotp();
        TestQris();
    }

    private static void RunInventoryAndSalesTests(SettingsRepository settings, string temp)
    {
        TestProductsAndSales(settings);
        TestCartDiscountAndOpname(settings);
        TestExcel(temp);
        TestExcelEdgeCases(temp);
        TestSupplierAndPurchaseOrder();
        TestPartialPurchaseReceipt();
        TestStockOpname();
        TestInventoryImprovements(settings, temp);
        TestSplitPaymentMemberAndCash();
        TestPaymentChange();
        TestReturnSettlement();
        TestMemberReturns();
        TestSingleStoreFeatures(settings, temp);
        TestBatchLedger();
        TestBatchMigration(temp);
        TestStrictMoneyAndCheckout();
        TestCashInvariants();
        TestReturnReports(temp, settings);
    }

    private static void RunSecurityAndHistoryTests(SettingsRepository settings)
    {
        TestAuth(settings);
        TestTotpLockout(settings);
        TestHistoryPaging(settings);
        TestSupportToken(settings);
        TestResumableRecovery(settings);
        TestPurchaseDraftEditing();
        TestDocumentNumbersAndZero(settings);
    }

    private static void RunBackupAndRestoreTests(SettingsRepository settings, string temp)
    {
        TestReportSnapshotsAndCancellation(settings);
        TestBackgroundBackup(settings);
        TestCancelableImport();
        TestAddSearchButton(settings);
        TestTransactionalAudit(settings);
        TestBackup(settings);
        TestReceipt(settings);
        TestRestore(settings);
        TestRestoreValidation(temp);
        TestAtomicRestore(temp);
        TestInstallerRestoreCommand(temp);
        TestBackupScheduler(settings);
        TestCategoryAndIndividualSettingsAudit(settings);
        TestBackupIntervals(settings);
        TestAuditLogs(settings);
        TestBackupRetention(settings);
        TestPinLockout(settings);
    }

    private static void RunReportingAndMaintenanceTests(SettingsRepository settings, string temp)
    {
        TestIntegrity();
        TestReportExport(temp, settings);
        TestUpdateService(temp, settings);
        TestChangelog();
        TestAppLog();
        TestReceiptAdvanced(settings, temp);
        TestRestoreRequiresRestart(temp);
    }
}
