using System.IO;
using System.Reflection;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.Services;

/// <summary>
/// Pre-flight for machines with a legacy PI SDK installed. AF SDK 3.2.1 on .NET 8 calls the
/// .NET Framework-only DirectoryInfo.GetAccessControl() while creating %ProgramData%\OSIsoft\AF.
/// Creating the directory first skips that code path; preloading the .NET 8 ACL assembly also
/// prevents an older copy from taking precedence.
/// </summary>
public static class AfSdkCompatibility
{
    public static string? LastError { get; private set; }

    public static void Prepare()
    {
        try
        {
            var afDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "OSIsoft",
                "AF");
            if (!Directory.Exists(afDirectory))
            {
                Directory.CreateDirectory(afDirectory);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AfSdkErrorLog.Write("compat.create-programdata-af", ex);
        }

        foreach (var name in new[] { "System.IO.FileSystem.AccessControl.dll", "System.Security.AccessControl.dll" })
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, name);
                if (File.Exists(path))
                {
                    Assembly.LoadFrom(path);
                }
            }
            catch (Exception ex)
            {
                LastError ??= ex.Message;
                AfSdkErrorLog.Write("compat.preload-" + name, ex);
            }
        }
    }
}
