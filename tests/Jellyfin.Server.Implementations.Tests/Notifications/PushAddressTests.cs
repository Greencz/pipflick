using Emby.Server.Implementations.Notifications;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

public static class PushAddressTests
{
    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc:def")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc")]
    [InlineData("https://web.push.apple.com/abc")]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc")]
    public static void KnownServices_AreAllowed(string address) => Assert.True(PushAddress.IsAllowed(address));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/fcm/send/abc")]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")]
    [InlineData("https://user:pw@fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com@evil.example/abc")]
    [InlineData("https://fcm.googleapis.com.evil.example/abc")]
    [InlineData("https://evilfcm.googleapis.com/abc")]
    [InlineData("https://googleapis.com/abc")]
    [InlineData("https://storage.googleapis.com/abc")]
    [InlineData("https://evil.example/?https://fcm.googleapis.com/")]
    [InlineData("https://evil.example#fcm.googleapis.com")]
    [InlineData("https://127.0.0.1/abc")]
    [InlineData("https://[::1]/abc")]
    [InlineData("https://192.168.0.10/abc")]
    [InlineData("https://localhost/abc")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://ſcm.googleapis.com/abc")]
    public static void EverythingElse_IsRefused(string? address) => Assert.False(PushAddress.IsAllowed(address));
}
