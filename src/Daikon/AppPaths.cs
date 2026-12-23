using System.Security.Cryptography;
using System.Text;

namespace Daikon;

public static class AppPaths
{
    /// <summary>Set to keep a separate set of reminders, for development and tests.</summary>
    public const string DataVariable = "DAIKON_DATA";

    static AppPaths()
    {
        var custom = Environment.GetEnvironmentVariable(DataVariable);
        IsCustom = !string.IsNullOrWhiteSpace(custom);
        Data = IsCustom
            ? Path.GetFullPath(custom!)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daikon");

        var identity = $"{Environment.UserDomainName}\\{Environment.UserName}|{Data.ToUpperInvariant()}";
        InstanceName = "Daikon-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
    }

    public static string Data { get; }

    /// <summary>With a custom data folder, Daikon leaves the registry (startup, menus, browsers) alone.</summary>
    public static bool IsCustom { get; }

    /// <summary>Names the mutex and the pipe: one running Daikon for each user and data folder.</summary>
    public static string InstanceName { get; }

    public static string Exe => Environment.ProcessPath!;

    public static string Extension => Path.Combine(AppContext.BaseDirectory, "extension");
}
