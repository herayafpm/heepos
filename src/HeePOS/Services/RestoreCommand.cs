using System.IO;
using System.Text;

namespace HeePOS.Services;

public static class RestoreCommand
{
    // Separate process entry point: do not initialize the live database or WPF.
    public static int Run(string[] args)
    {
        if (args.Length != 4 || args[0] is not ("validate" or "restore") ||
            args.Skip(1).Any(path => !Path.IsPathFullyQualified(path))) return 2;
        Environment.SetEnvironmentVariable("HEEPOS_DATA", args[2]);
        try
        {
            var service = new RestoreService();
            bool success;
            string message;
            if (args[0] == "validate")
            {
                var result = service.Validate(args[1]);
                success = result.IsValid;
                message = result.Message;
            }
            else
            {
                var result = service.Restore(args[1]);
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
