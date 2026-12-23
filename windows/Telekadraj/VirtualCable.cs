using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Telekadraj;

/// <summary>
/// Downloads VB-CABLE from its maker and opens its own setup. Windows needs a signed driver before other
/// apps can see a new microphone, and VB-CABLE is donationware, so the user must see where it comes from.
/// </summary>
static class VirtualCable
{
    public const string HomePage = "https://vb-audio.com/Cable/";
    const string Package = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";
    const string Sha256 = "BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90";

    /// <returns>False when the user declines the Windows permission prompt.</returns>
    public static async Task<bool> Install()
    {
        var dir = Directory.CreateTempSubdirectory("telekadraj-cable-").FullName;
        try
        {
            await Download(dir);
            using var setup = Process.Start(new ProcessStartInfo(Path.Combine(dir, "VBCABLE_Setup_x64.exe")) { UseShellExecute = true, Verb = "runas", WorkingDirectory = dir });
            if (setup is not null) await setup.WaitForExitAsync();
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return false; }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static async Task Download(string dir)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var zip = await http.GetByteArrayAsync(Package);
        if (Convert.ToHexString(SHA256.HashData(zip)) != Sha256) throw new InvalidDataException("VB-CABLE package has changed");
        using var archive = new ZipArchive(new MemoryStream(zip));
        archive.ExtractToDirectory(dir);
    }
}
