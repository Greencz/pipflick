using System;
using System.Buffers.Text;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Model.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Keeps the browsers that show messages while the app is closed in the database.
/// </summary>
public sealed class PushDevices : IPushDevices, IDisposable
{
    /// <summary>
    /// How many devices one person can have.
    /// </summary>
    internal const int MaxDevices = 10;

    private const int MaxNameLength = 100;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IDeviceManager _deviceManager;
    private readonly IPushSender _sender;
    private readonly PushKeys _keys;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="PushDevices"/> class.
    /// </summary>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="deviceManager">Which devices are signed in.</param>
    /// <param name="sender">What sends the messages.</param>
    /// <param name="keys">The keys of this server.</param>
    /// <param name="timeProvider">The clock.</param>
    public PushDevices(IDbContextFactory<JellyfinDbContext> dbProvider, IDeviceManager deviceManager, IPushSender sender, PushKeys keys, TimeProvider timeProvider)
    {
        _dbProvider = dbProvider;
        _deviceManager = deviceManager;
        _sender = sender;
        _keys = keys;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<PushDevicesDto> GetAsync(Guid userId, string? deviceId)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var devices = await context.PushDevices
                .AsNoTracking()
                .Where(i => i.UserId.Equals(userId))
                .OrderByDescending(i => i.DateLastSeen)
                .ToListAsync()
                .ConfigureAwait(false);

            // One that signed out gets nothing until somebody signs in there again
            var signedIn = _deviceManager.GetDevices(new DeviceQuery { UserId = userId }).Items.Select(i => i.DeviceId).ToHashSet();
            return new PushDevicesDto(
                _keys.Public,
                devices
                    .Where(i => signedIn.Contains(i.DeviceId))
                    .Select(i => new PushDeviceDto(
                        i.Id,
                        i.Name,
                        i.DeviceId == deviceId,
                        DateTime.SpecifyKind(i.DateAdded, DateTimeKind.Utc),
                        DateTime.SpecifyKind(i.DateLastSeen, DateTimeKind.Utc)))
                    .ToList());
        }
    }

    /// <inheritdoc />
    public async Task<PushRegistrationResult> RegisterAsync(Guid userId, PushRegistration registration)
    {
        if (registration.Endpoint.Length > PushDevice.MaxEndpointLength || !PushAddress.IsAllowed(registration.Endpoint) || !AreKeys(registration.PublicKey, registration.Secret))
        {
            return PushRegistrationResult.NotAllowed;
        }

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var mine = await context.PushDevices.Where(i => i.UserId.Equals(userId)).OrderByDescending(i => i.DateLastSeen).ToListAsync().ConfigureAwait(false);
                var device = mine.FirstOrDefault(i => i.DeviceId == registration.DeviceId);
                if (device is null && registration.OnlyIfKnown)
                {
                    return PushRegistrationResult.Unknown;
                }

                // One browser has one address, so whoever used it before gets nothing here any more
                context.PushDevices.RemoveRange(await context.PushDevices.Where(i => i.Endpoint == registration.Endpoint && i.DeviceId != registration.DeviceId).ToListAsync().ConfigureAwait(false));
                context.PushDevices.RemoveRange(await context.PushDevices.Where(i => i.Endpoint == registration.Endpoint && !i.UserId.Equals(userId)).ToListAsync().ConfigureAwait(false));
                if (device is null)
                {
                    context.PushDevices.RemoveRange(mine.Skip(MaxDevices - 1));
                    device = new PushDevice
                    {
                        Id = Guid.NewGuid(),
                        UserId = userId,
                        DeviceId = registration.DeviceId,
                        Name = string.Empty,
                        Endpoint = string.Empty,
                        PublicKey = string.Empty,
                        Secret = string.Empty,
                        ServerKey = string.Empty,
                        DateAdded = now
                    };
                    context.PushDevices.Add(device);
                }

                device.Name = registration.Name.Length > MaxNameLength ? registration.Name[..MaxNameLength] : registration.Name;
                device.Endpoint = registration.Endpoint;
                device.PublicKey = registration.PublicKey;
                device.Secret = registration.Secret;
                device.ServerKey = _keys.Public;
                device.TimeZone = registration.TimeZone is { } zone && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _) ? zone : null;
                device.DateLastSeen = now;
                await context.SaveChangesAsync().ConfigureAwait(false);
                return PushRegistrationResult.Saved;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(Guid userId, Guid id)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.PushDevices.Where(i => i.UserId.Equals(userId) && i.Id.Equals(id)).ExecuteDeleteAsync().ConfigureAwait(false) > 0;
        }
    }

    /// <inheritdoc />
    public async Task<bool?> TestAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        PushDevice? device;
        var context = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            device = await context.PushDevices.AsNoTracking().FirstOrDefaultAsync(i => i.UserId.Equals(userId) && i.Id.Equals(id), cancellationToken).ConfigureAwait(false);
        }

        if (device is null)
        {
            return null;
        }

        var test = new NotificationDto(0, NotificationKind.Group, NotificationEvent.Test, null, new NotificationDetails(), _timeProvider.GetUtcNow().UtcDateTime, false, "test");
        return await _sender.SendAsync(new PushJob(device, new PushPayload(test.Tag, test), true, TimeSpan.FromMinutes(5)), cancellationToken).ConfigureAwait(false) == PushResult.Sent;
    }

    /// <inheritdoc />
    public void Dispose() => _writeLock.Dispose();

    /// <summary>
    /// Whether these are a point on the curve and 16 bytes. Anything else could never be sent to.
    /// </summary>
    private static bool AreKeys(string publicKey, string secret)
    {
        try
        {
            var point = Base64Url.DecodeFromChars(publicKey);
            if (point.Length != 65 || point[0] != 4 || Base64Url.DecodeFromChars(secret).Length != 16)
            {
                return false;
            }

            using var key = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..] }
            });
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
