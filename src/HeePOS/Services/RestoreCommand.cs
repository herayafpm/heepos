using System.IO;
using System.Text;

namespace HeePOS.Services;

public static class RestoreCommand
{
    // Separate process entry point: do not initialize the live database or WPF.
    public static int Run(string[] args)
    {
        if (args.Length is not (4 or 5) || args[0] is not ("validate" or "restore") ||
            args.Skip(1).Any(path => !Path.IsPathFullyQualified(path))) return 2;
        var sourcePath = Path.GetFullPath(args[1]);
        var dataDirectory = Path.GetFullPath(args[2]).TrimEnd('\\', '/');
        var reportPath = Path.GetFullPath(args[3]);
        var dataPrefix = dataDirectory + Path.DirectorySeparatorChar;
        if (reportPath.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(reportPath, dataDirectory, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(reportPath, sourcePath, StringComparison.OrdinalIgnoreCase))
            return 2;
        if (args.Length == 5 && string.Equals(reportPath, Path.GetFullPath(args[4]), StringComparison.OrdinalIgnoreCase))
            return 2;
        Environment.SetEnvironmentVariable("HEEPOS_DATA", args[2]);
        var keyPath = args.Length == 5 ? args[4] : null;
        try
        {
            var service = new RestoreService();
            bool success;
            string message;
            if (args[0] == "validate")
            {
                var result = service.Validate(args[1], keyPath);
                success = result.IsValid;
                message = result.Message;
            }
            else
            {
                var result = service.Restore(args[1], keyPath: keyPath);
                success = result.Success;
                message = result.Message + Environment.NewLine + "Cadangan data lama: " + result.BackupFolder;
            }
            // Reporting is secondary once the atomic restore has committed.
            try { File.WriteAllText(args[3], message, new UTF8Encoding(false)); }
            catch when (success && args[0] == "restore") { }
            return success ? 0 : 1;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(args[3], ex.Message, new UTF8Encoding(false)); } catch { }
            return 1;
        }
    }
}
