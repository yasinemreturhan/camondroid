using System.Diagnostics;
using PhoneCam.Media;

namespace PhoneCam.Obs;

/// <summary>Describes the dependency-free MVP path: an OBS Media Source consuming the local UDP relay.</summary>
public static class ObsIntegration
{
    public static string MediaSourceUrl => FfmpegVideoPipeline.DefaultObsMediaSource;
    public static string AudioSourceUrl => FfmpegAudioPipeline.DefaultObsAudioSource;

    public static bool IsObsRunning()
    {
        try { return Process.GetProcessesByName("obs64").Length > 0 || Process.GetProcessesByName("obs32").Length > 0; }
        catch (InvalidOperationException) { return false; }
    }

    public static string SetupInstructions =>
        $"OBS > Kaynaklar > Medya Kaynağı açın, Yerel Dosya seçimini kapatın ve Girdi alanına {MediaSourceUrl} yazın.";
}
