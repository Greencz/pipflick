using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Notifications;
using MediaBrowser.Controller.Notifications;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

public sealed class PushDevicesTests : PushTestBase
{
    [Fact]
    public async Task Keys_AreMadeOnceAndKept()
    {
        var first = (Keys.Public, Keys.Private);
        Assert.Equal(87, first.Public.Length);
        var again = new PushKeys(Paths, NullLogger<PushKeys>.Instance);
        Assert.Equal(first, (again.Public, again.Private));

        var file = Path.Combine(Paths.DataPath, "push-keys");
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }

        // A broken file is no reason to be without messages for ever
        await File.WriteAllTextAsync(file, "broken", TestContext.Current.CancellationToken);
        Assert.NotEqual(first.Public, new PushKeys(Paths, NullLogger<PushKeys>.Instance).Public);
    }

    [Fact]
    public async Task Register_RefusesOtherAddressesAndKeys()
    {
        Assert.Equal(PushRegistrationResult.NotAllowed, await AddPhone(Ben, "https://192.168.0.10/x"));
        Assert.Equal(PushRegistrationResult.NotAllowed, await AddPhone(Ben, "https://fcm.googleapis.com/" + new string('x', 1000)));
        Assert.Equal(PushRegistrationResult.NotAllowed, await PushDevices.RegisterAsync(Ben.Id, Registration("phone-ben") with { PublicKey = "AAAA" }));
        Assert.Equal(PushRegistrationResult.NotAllowed, await PushDevices.RegisterAsync(Ben.Id, Registration("phone-ben") with { PublicKey = "not base64!" }));
        Assert.Equal(PushRegistrationResult.NotAllowed, await PushDevices.RegisterAsync(Ben.Id, Registration("phone-ben") with { Secret = "AAAA" }));
        Assert.Empty((await PushDevices.GetAsync(Ben.Id, null)).Devices);
    }

    [Fact]
    public async Task Devices_BelongToOnePerson()
    {
        await AddPhone(Ben);
        await PushDevices.RegisterAsync(Ben.Id, Registration("desk-ben", zone: "Moon/Base"));
        await AddPhone(Ben);
        var bens = await PushDevices.GetAsync(Ben.Id, "phone-ben");
        Assert.Equal(Keys.Public, bens.PublicKey);
        Assert.Equal(2, bens.Devices.Count);
        var phone = bens.Devices.Single(i => i.IsThis);
        Assert.Equal("phone-ben", phone.Name);

        // Nobody else sees it, removes it or sends to it
        Assert.Empty((await PushDevices.GetAsync(Carl.Id, "phone-ben")).Devices);
        Assert.False(await PushDevices.RemoveAsync(Carl.Id, phone.Id));
        Assert.Null(await PushDevices.TestAsync(Carl.Id, phone.Id, CancellationToken.None));
        Sender.Verify(m => m.SendAsync(It.IsAny<PushJob>(), It.IsAny<CancellationToken>()), Times.Never);

        Assert.True(await PushDevices.TestAsync(Ben.Id, phone.Id, CancellationToken.None));
        Assert.True(await PushDevices.RemoveAsync(Ben.Id, phone.Id));
        Assert.Single((await PushDevices.GetAsync(Ben.Id, null)).Devices);

        // It does not come back by itself
        Assert.Equal(PushRegistrationResult.Unknown, await PushDevices.RegisterAsync(Ben.Id, Registration("phone-ben", onlyIfKnown: true)));
    }

    [Fact]
    public async Task Browser_ThatSomebodyElseUsesNow_LeavesTheOneBefore()
    {
        const string Address = "https://fcm.googleapis.com/fcm/send/same";
        await AddPhone(Ben, Address);
        await AddPhone(Carl, Address);
        Assert.Empty((await PushDevices.GetAsync(Ben.Id, null)).Devices);
        Assert.Single((await PushDevices.GetAsync(Carl.Id, null)).Devices);
    }

    [Fact]
    public async Task SignedOutDevice_IsNotListed()
    {
        await AddPhone(Ben);
        SignedOut.Add("phone-ben");
        Assert.Empty((await PushDevices.GetAsync(Ben.Id, null)).Devices);
    }

    [Fact]
    public async Task Devices_AreNotKeptWithoutEnd()
    {
        for (var i = 0; i < 15; i++)
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(PushRegistrationResult.Saved, await PushDevices.RegisterAsync(Ben.Id, Registration($"browser-{i}")));
        }

        using var context = CreateDbContext();
        Assert.Equal(PushDevices.MaxDevices, context.PushDevices.Count());
        Assert.Contains(context.PushDevices, i => i.DeviceId == "browser-14");
        Assert.DoesNotContain(context.PushDevices, i => i.DeviceId == "browser-0");
    }
}
