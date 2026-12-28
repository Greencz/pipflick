using System.ComponentModel;
using MediaBrowser.Model.Notifications;
using MediaBrowser.Model.Session;

namespace MediaBrowser.Controller.Net.WebSocketMessages.Outbound;

/// <summary>
/// Notifications message.
/// </summary>
public class NotificationsMessage : OutboundWebSocketMessage<NotificationUpdate>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationsMessage"/> class.
    /// </summary>
    /// <param name="data">The update.</param>
    public NotificationsMessage(NotificationUpdate data)
        : base(data)
    {
    }

    /// <inheritdoc />
    [DefaultValue(SessionMessageType.Notifications)]
    public override SessionMessageType MessageType => SessionMessageType.Notifications;
}
