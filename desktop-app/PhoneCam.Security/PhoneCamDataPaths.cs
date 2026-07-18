namespace PhoneCam.Security;

/// <summary>Resolves a rooted, current-user data directory on every supported desktop platform.</summary>
public static class PhoneCamDataPaths
{
    public static string DefaultDirectory()
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localApplicationData))
            return Path.Combine(localApplicationData, "PhoneCam Pro");

        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgDataHome) && Path.IsPathRooted(xdgDataHome))
            return Path.Combine(xdgDataHome, "PhoneCam Pro");

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
            userProfile = Environment.GetEnvironmentVariable("HOME");
        if (string.IsNullOrWhiteSpace(userProfile) || !Path.IsPathRooted(userProfile))
            throw new InvalidOperationException("Kullanıcı veri dizini belirlenemedi.");

        return Path.Combine(userProfile, ".local", "share", "PhoneCam Pro");
    }
}
