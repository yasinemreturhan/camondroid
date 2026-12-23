using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Telekadraj;

/// <summary>
/// Downloads and installs usbip-win2 (BSD, signed by Microsoft), the open source driver behind <see cref="UsbMic"/>.
/// Windows only accepts a new microphone from a signed driver.
/// </summary>
static class MicDriver
{
    public const string HomePage = "https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1";
    const string Setup = "https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe";
    const string Sha256 = "38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A";

    /// <returns>False when the user declines the Windows permission prompt.</returns>
    public static async Task<bool> Install()
    {
        var dir = Directory.CreateTempSubdirectory("telekadraj-mic-").FullName;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var file = await http.GetByteArrayAsync(Setup);
            if (Convert.ToHexString(SHA256.HashData(file)) != Sha256) throw new InvalidDataException("the driver package has changed");
            var path = Path.Combine(dir, "usbip-setup.exe");
            await File.WriteAllBytesAsync(path, file);
            using var setup = Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /COMPONENTS=main,client") { UseShellExecute = true, Verb = "runas" });
            if (setup is not null) await setup.WaitForExitAsync();
            return UsbMic.DriverInstalled ? true : throw new IOException("driver setup failed");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return false; }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
