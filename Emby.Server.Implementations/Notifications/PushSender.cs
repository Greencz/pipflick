using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// Sends messages through the push services of the browsers. Nothing in the app waits for it.
/// </summary>
public sealed class PushSender : BackgroundService, IPushSender
{
    /// <summary>
    /// The name of the http client. It follows no redirects and logs no addresses.
    /// </summary>
    public const string HttpClientName = "Push";

    /// <summary>
    /// Push services want to know whom to ask when a server misbehaves.
    /// </summary>
    private const string Contact = "https://github.com/Greencz/pipflick";

    private const int MaxWaiting = 500;

    /// <summary>
    /// Messages to one device keep their order, and a slow push service does not hold up all the others.
    /// </summary>
    private readonly Channel<PushJob>[] _lanes = Enumerable.Range(0, 4)
        .Select(_ => Channel.CreateBounded<PushJob>(new BoundedChannelOptions(MaxWaiting) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }))
        .ToArray();

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly PushKeys _keys;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PushSender> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PushSender"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The http client factory.</param>
    /// <param name="dbProvider">The database context factory.</param>
    /// <param name="keys">The keys of this server.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public PushSender(IHttpClientFactory httpClientFactory, IDbContextFactory<JellyfinDbContext> dbProvider, PushKeys keys, TimeProvider timeProvider, ILogger<PushSender> logger)
    {
        _httpClientFactory = httpClientFactory;
        _dbProvider = dbProvider;
        _keys = keys;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Gets how long to wait before trying again. After the last one the message is given up.
    /// </summary>
    internal static IReadOnlyList<TimeSpan> Pauses { get; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60)];

    /// <inheritdoc />
    public void Queue(PushJob job) => _lanes[(uint)job.Device.Id.GetHashCode() % _lanes.Length].Writer.TryWrite(job);

    /// <inheritdoc />
    public async Task<PushResult> SendAsync(PushJob job, CancellationToken cancellationToken)
    {
        var device = job.Device;
        if (!PushAddress.IsAllowed(device.Endpoint) || device.ServerKey != _keys.Public)
        {
            // The device trusts keys this server no longer has. It signs up again when the app is opened there.
            await ForgetAsync(device).ConfigureAwait(false);
            return PushResult.Gone;
        }

        var result = await PostAsync(job, cancellationToken).ConfigureAwait(false);
        if (result == PushResult.Gone)
        {
            await ForgetAsync(device).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Sends a message, and tries again when it does not work. Internal for the tests.
    /// </summary>
    /// <param name="job">The message.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the push service said in the end.</returns>
    internal async Task<PushResult> SendPatientlyAsync(PushJob job, CancellationToken cancellationToken)
    {
        var result = await SendAsync(job, cancellationToken).ConfigureAwait(false);
        foreach (var pause in Pauses)
        {
            if (result != PushResult.Later)
            {
                break;
            }

            await Task.Delay(pause, _timeProvider, cancellationToken).ConfigureAwait(false);
            result = await SendAsync(job, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(_lanes.Select(lane => WorkAsync(lane.Reader, stoppingToken)));

    private async Task WorkAsync(ChannelReader<PushJob> lane, CancellationToken stoppingToken)
    {
        await foreach (var job in lane.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await SendPatientlyAsync(job, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Could not send a message to a device");
            }
        }
    }

    private async Task<PushResult> PostAsync(PushJob job, CancellationToken cancellationToken)
    {
        var device = job.Device;
        var host = new Uri(device.Endpoint).Host;
        try
        {
            using var authentication = new VapidAuthentication(_keys.Public, _keys.Private) { Subject = Contact };
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            var service = new PushServiceClient(client) { DefaultAuthentication = authentication, AutoRetryAfter = false };
            var subscription = new PushSubscription { Endpoint = device.Endpoint };
            subscription.SetKey(PushEncryptionKeyName.P256DH, device.PublicKey);
            subscription.SetKey(PushEncryptionKeyName.Auth, device.Secret);
            var message = new PushMessage(JsonSerializer.Serialize(job.Payload, NotificationRules.Json))
            {
                Topic = job.Payload.Tag,
                TimeToLive = (int)job.KeepFor.TotalSeconds,
                Urgency = job.IsUrgent ? PushMessageUrgency.High : PushMessageUrgency.Normal
            };
            await service.RequestPushMessageDeliveryAsync(subscription, message, cancellationToken).ConfigureAwait(false);
            return PushResult.Sent;
        }
        catch (PushServiceClientException ex)
        {
            // The address is a secret, so the log only gets the name of the push service
            _logger.LogWarning("{Host} answered {StatusCode} to a message for a device", host, (int)ex.StatusCode);
            return ex.StatusCode switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.Gone => PushResult.Gone,
                HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => PushResult.Later,
                _ => PushResult.Refused
            };
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning("{Host} did not answer: {Reason}", host, ex.GetType().Name);
            return PushResult.Later;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            _logger.LogWarning("The keys of a device cannot be used: {Reason}", ex.GetType().Name);
            return PushResult.Gone;
        }
    }

    private async Task ForgetAsync(PushDevice device)
    {
        var context = await _dbProvider.CreateDbContextAsync().ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            // Unless the browser got a new address in the meantime
            await context.PushDevices.Where(i => i.Id.Equals(device.Id) && i.Endpoint == device.Endpoint && i.ServerKey == device.ServerKey).ExecuteDeleteAsync().ConfigureAwait(false);
        }
    }
}
