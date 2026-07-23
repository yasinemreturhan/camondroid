using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

public sealed class VirtualCameraErrorMapperTests
{
    [Fact]
    public void MapsAccessDeniedToPrivacyMessage()
    {
        var message = VirtualCameraErrorMapper.ToFriendlyMessage(unchecked((int)0x80070005)); // E_ACCESSDENIED
        Assert.Contains("Gizlilik", message);
    }

    [Fact]
    public void MapsSuccessToNull()
    {
        Assert.Null(VirtualCameraErrorMapper.ToFriendlyMessage(0)); // S_OK
    }

    [Fact]
    public void MapsUnknownHResultToGenericMessageContainingTheCode()
    {
        var message = VirtualCameraErrorMapper.ToFriendlyMessage(unchecked((int)0x80004005)); // E_FAIL
        Assert.Contains("80004005", message);
    }
}
