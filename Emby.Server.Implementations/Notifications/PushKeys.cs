using System;
using System.Buffers.Text;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Notifications;

/// <summary>
/// The keys push services know this server by. It makes them itself.
/// They are in a file of their own instead of in the settings, because those can be read through the dashboard.
/// </summary>
public sealed class PushKeys
{
    private readonly Lock _lock = new();
    private readonly string _path;
    private readonly ILogger<PushKeys> _logger;
    private (string Public, string Private)? _keys;

    /// <summary>
    /// Initializes a new instance of the <see cref="PushKeys"/> class.
    /// </summary>
    /// <param name="paths">Where this server keeps its data.</param>
    /// <param name="logger">The logger.</param>
    public PushKeys(IApplicationPaths paths, ILogger<PushKeys> logger)
    {
        _path = Path.Combine(paths.DataPath, "push-keys");
        _logger = logger;
    }

    /// <summary>
    /// Gets the key every browser may know.
    /// </summary>
    public string Public => Get().Public;

    /// <summary>
    /// Gets the key that never leaves this server.
    /// </summary>
    internal string Private => Get().Private;

    private static (string Public, string Private)? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(path));
            return Export(key);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            return null;
        }
    }

    private static (string Public, string Private) Export(ECDsa key)
    {
        var parameters = key.ExportParameters(true);
        return (Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]), Base64Url.EncodeToString(parameters.D!));
    }

    private (string Public, string Private) Get()
    {
        lock (_lock)
        {
            return _keys ??= Read(_path) ?? Create();
        }
    }

    private (string Public, string Private) Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var file = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            file.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        // Never half a file, even when the power goes out
        var temporary = _path + ".new";
        File.Delete(temporary);
        using (var writer = new StreamWriter(temporary, file))
        {
            writer.Write(key.ExportPkcs8PrivateKeyPem());
        }

        File.Move(temporary, _path, true);
        _logger.LogInformation("Made new keys for messages to phones and computers");
        return Export(key);
    }
}
