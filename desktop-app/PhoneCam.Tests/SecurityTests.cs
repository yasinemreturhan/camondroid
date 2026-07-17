using PhoneCam.Security;

namespace PhoneCam.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void PairingOfferCanOnlyBeConsumedOnce()
    {
        var manager = new PairingOfferManager();
        var offer = manager.Create("192.168.1.10", 45820, new string('a', 64));

        Assert.True(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
        Assert.False(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
    }

    [Fact]
    public void InvalidSecretDoesNotConsumeOffer()
    {
        var manager = new PairingOfferManager();
        var offer = manager.Create("192.168.1.10", 45820, new string('a', 64));

        Assert.False(manager.TryConsume(offer.Nonce, offer.OneTimeSecret + "x"));
        Assert.True(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(4, 30)]
    [InlineData(99, 30)]
    public void BackoffIsBounded(int attempt, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PhoneCam.Core.ReconnectBackoff.ForAttempt(attempt));
}
