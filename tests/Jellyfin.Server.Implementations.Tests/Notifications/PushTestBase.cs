using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Emby.Server.Implementations.Notifications;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Entities.Security;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Server.Implementations.Tests.Item;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

/// <summary>
/// Anna is the administrator, Ben and Carl are friends. Everybody is signed in on "phone-name" and "desk-name".
/// </summary>
public abstract class PushTestBase : SqliteDbTestFixture
{
    private readonly string _folder = Directory.CreateTempSubdirectory("push").FullName;

    protected PushTestBase()
    {
        Anna.AddDefaultPermissions();
        Ben.AddDefaultPermissions();
        Carl.AddDefaultPermissions();
        Anna.SetPermission(PermissionKind.IsAdministrator, true);
        Everyone = [Anna, Ben, Carl];
        using (var context = CreateDbContext())
        {
            context.Users.AddRange(Everyone);
            context.SaveChanges();
        }

        Users.Setup(m => m.GetUsers()).Returns(Everyone);
        Users.Setup(m => m.GetUserById(It.IsAny<Guid>())).Returns((Guid id) => Everyone.FirstOrDefault(user => user.Id.Equals(id)));
        Devices.Setup(m => m.GetDevices(It.IsAny<DeviceQuery>())).Returns((DeviceQuery query) =>
        {
            var name = Everyone.Single(i => i.Id.Equals(query.UserId.GetValueOrDefault())).Username;
            return new QueryResult<Device>(new[] { "phone-" + name, "desk-" + name }
                .Where(i => (query.DeviceId is null || query.DeviceId == i) && !SignedOut.Contains(i))
                .Select(i => new Device(query.UserId!.Value, "PipFlick", "1", i, i))
                .ToList());
        });
        Sender.Setup(m => m.Queue(It.IsAny<PushJob>())).Callback(Sent.Add);

        var paths = new Mock<IApplicationPaths>();
        paths.Setup(m => m.DataPath).Returns(_folder);
        Paths = paths.Object;
        Keys = new PushKeys(Paths, NullLogger<PushKeys>.Instance);
        PushDevices = new PushDevices(CreateDbContextFactory(), Devices.Object, Sender.Object, Keys, Clock);
    }

    protected User Anna { get; } = new("anna", "provider", "provider");

    protected User Ben { get; } = new("ben", "provider", "provider");

    protected User Carl { get; } = new("carl", "provider", "provider");

    protected IReadOnlyList<User> Everyone { get; }

    protected Clock Clock { get; } = new();

    protected Mock<IUserManager> Users { get; } = new();

    protected Mock<IDeviceManager> Devices { get; } = new();

    protected HashSet<string> SignedOut { get; } = [];

    protected Mock<IPushSender> Sender { get; } = new();

    protected List<PushJob> Sent { get; } = [];

    protected IApplicationPaths Paths { get; }

    protected PushKeys Keys { get; }

    private protected PushDevices PushDevices { get; }

    protected static PushRegistration Registration(string deviceId, string? address = null, string? zone = "UTC", bool onlyIfKnown = false)
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(false).Q;
        return new PushRegistration(
            deviceId,
            deviceId,
            address ?? "https://fcm.googleapis.com/fcm/send/" + deviceId,
            Base64Url.EncodeToString([4, .. point.X!, .. point.Y!]),
            Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)),
            zone,
            onlyIfKnown);
    }

    protected Task<PushRegistrationResult> AddPhone(User user, string? address = null, string? zone = "UTC")
        => PushDevices.RegisterAsync(user.Id, Registration("phone-" + user.Username, address, zone));

    protected override void Dispose(bool disposing)
    {
        PushDevices.Dispose();
        Directory.Delete(_folder, true);
        base.Dispose(disposing);
    }
}
