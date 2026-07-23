namespace PhoneCam.VirtualCamera;

public static class VirtualCameraErrorMapper
{
    private const int SOk = 0;
    private const int EAccessDenied = unchecked((int)0x80070005);

    public static string? ToFriendlyMessage(int hresult)
    {
        if (hresult == SOk) return null;

        return hresult switch
        {
            EAccessDenied =>
                "Windows kamera gizlilik ayarı erişimi engelliyor. Ayarlar > Gizlilik ve güvenlik > Kamera'yı kontrol edin.",
            _ => $"Sanal kamera başlatılamadı (HRESULT 0x{hresult:X8}).",
        };
    }
}
