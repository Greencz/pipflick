using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Notifications;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Notifications;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Notifications;

public sealed class PushSenderTests : PushTestBase
{
    private readonly PushService _service = new();
    private readonly LogBook _log = new();
    private readonly PushSender _sender;

    public PushSenderTests()
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(m => m.CreateClient(PushSender.HttpClientName)).Returns(() => new HttpClient(_service, false));
        _sender = new PushSender(factory.Object, CreateDbContextFactory(), Keys, Clock, _log);
    }

    [Fact]
    public async Task Message_IsLockedAndSigned()
    {
        var job = await Job();
        Assert.Equal(PushResult.Sent, await _sender.SendAsync(job, CancellationToken.None));
        var (request, body) = Assert.Single(_service.Requests);
        Assert.Equal(job.Device.Endpoint, request.RequestUri!.AbsoluteUri);
        Assert.Contains("aes128gcm", request.Content!.Headers.ContentEncoding);
        Assert.StartsWith("vapid", request.Headers.Authorization!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("high", Assert.Single(request.Headers.GetValues("Urgency")));
        Assert.Equal("1800", Assert.Single(request.Headers.GetValues("TTL")));
        Assert.Equal(job.Payload.Tag, Assert.Single(request.Headers.GetValues("Topic")));
        Assert.DoesNotContain("Charade", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Keys.Private, request.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task DeadDevice_IsForgotten(HttpStatusCode answer)
    {
        var job = await Job();
        _service.Answers.Enqueue(answer);
        Assert.Equal(PushResult.Gone, await _sender.SendPatientlyAsync(job, CancellationToken.None));
        Assert.Single(_service.Requests);
        using var context = CreateDbContext();
        Assert.Empty(context.PushDevices);
    }

    [Fact]
    public async Task DeadAddress_DoesNotRemoveTheNewOne()
    {
        var job = await Job();
        await AddPhone(Ben, "https://fcm.googleapis.com/fcm/send/new");
        _service.Answers.Enqueue(HttpStatusCode.Gone);
        await _sender.SendAsync(job, CancellationToken.None);
        using var context = CreateDbContext();
        Assert.EndsWith("new", Assert.Single(context.PushDevices).Endpoint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BusyService_IsAskedAgain_ButNotForEver()
    {
        var job = await Job();
        _service.Answers.Enqueue(HttpStatusCode.ServiceUnavailable);
        _service.Answers.Enqueue(HttpStatusCode.TooManyRequests);
        Assert.Equal(PushResult.Sent, await _sender.SendPatientlyAsync(job, CancellationToken.None));
        Assert.Equal(3, _service.Requests.Count);

        _service.Requests.Clear();
        _service.IsDown = true;
        Assert.Equal(PushResult.Later, await _sender.SendPatientlyAsync(job, CancellationToken.None));
        Assert.Equal(PushSender.Pauses.Count + 1, _service.Requests.Count);
        using var context = CreateDbContext();
        Assert.Single(context.PushDevices);
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task OtherAnswers_AreTheEndOfIt(HttpStatusCode answer)
    {
        var job = await Job();
        _service.Answers.Enqueue(answer);
        Assert.Equal(PushResult.Refused, await _sender.SendPatientlyAsync(job, CancellationToken.None));
        Assert.Single(_service.Requests);
    }

    [Fact]
    public async Task AddressThatIsNoPushService_IsNeverCalled()
    {
        // Even when it got into the database somehow
        var job = await Job();
        job.Device.Endpoint = "https://192.168.0.10/x";
        Assert.Equal(PushResult.Gone, await _sender.SendAsync(job, CancellationToken.None));
        Assert.Empty(_service.Requests);
    }

    [Fact]
    public async Task DeviceThatTrustsOldKeys_IsForgotten()
    {
        var job = await Job();
        using (var context = CreateDbContext())
        {
            context.PushDevices.Single().ServerKey = "old";
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        job.Device.ServerKey = "old";
        Assert.Equal(PushResult.Gone, await _sender.SendAsync(job, CancellationToken.None));
        Assert.Empty(_service.Requests);
        using var after = CreateDbContext();
        Assert.Empty(after.PushDevices);
    }

    [Fact]
    public async Task Log_HasNoSecrets()
    {
        var job = await Job();
        foreach (var answer in new[] { HttpStatusCode.Forbidden, HttpStatusCode.InternalServerError, HttpStatusCode.Gone })
        {
            _service.Answers.Enqueue(answer);
            await _sender.SendAsync(job, CancellationToken.None);
        }

        _service.IsDown = true;
        await _sender.SendAsync(job, CancellationToken.None);
        Assert.Equal(4, _log.Lines.Count);
        Assert.All(_log.Lines, line =>
        {
            Assert.Contains("fcm.googleapis.com", line, StringComparison.Ordinal);
            Assert.DoesNotContain("phone-ben", line, StringComparison.Ordinal);
            Assert.DoesNotContain(job.Device.Secret, line, StringComparison.Ordinal);
            Assert.DoesNotContain(Keys.Private, line, StringComparison.Ordinal);
        });
    }

    protected override void Dispose(bool disposing)
    {
        _sender.Dispose();
        _service.Dispose();
        base.Dispose(disposing);
    }

    private async Task<PushJob> Job()
    {
        await AddPhone(Ben);
        using var context = CreateDbContext();
        PushDevice device = context.PushDevices.Single();
        var notification = new NotificationDto(1, NotificationKind.Group, NotificationEvent.GroupStarted, "anna", new() { Title = "Charade" }, DateTime.UtcNow, false, NotificationRules.GetTag("group:1"));
        return new PushJob(device, new PushPayload(notification.Tag, notification, true), true, TimeSpan.FromMinutes(30));
    }

    /// <summary>
    /// Answers like a push service would.
    /// </summary>
    private sealed class PushService : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public Queue<HttpStatusCode> Answers { get; } = new();

        public bool IsDown { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            if (IsDown)
            {
                throw new HttpRequestException("Nobody there");
            }

            var answer = new HttpResponseMessage(Answers.TryDequeue(out var next) ? next : HttpStatusCode.Created);
            answer.Headers.Location = new Uri("https://192.168.0.10/x");
            return answer;
        }
    }

    private sealed class LogBook : ILogger<PushSender>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception) + exception);
    }
}
