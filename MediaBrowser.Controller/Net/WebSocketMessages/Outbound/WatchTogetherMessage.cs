using System.ComponentModel;
using MediaBrowser.Model.Session;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.Net.WebSocketMessages.Outbound;

/// <summary>
/// Watch together message.
/// </summary>
public class WatchTogetherMessage : OutboundWebSocketMessage<WatchTogetherUpdate>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WatchTogetherMessage"/> class.
    /// </summary>
    /// <param name="data">The update.</param>
    public WatchTogetherMessage(WatchTogetherUpdate data)
        : base(data)
    {
    }

    /// <inheritdoc />
    [DefaultValue(SessionMessageType.WatchTogether)]
    public override SessionMessageType MessageType => SessionMessageType.WatchTogether;
}
