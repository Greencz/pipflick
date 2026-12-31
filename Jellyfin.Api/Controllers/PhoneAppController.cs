using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Mime;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Api.Attributes;
using Jellyfin.Api.Models.PhoneAppDtos;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Gives the Android app to people, who may not have an account yet. The app lies in a folder "phone-app", next to "app.json",
/// which says what it is. The one in the data of the server comes first: somebody built it with a key of their own, and phones
/// take no update that is signed with another one. Otherwise it is the one that came with the server, if there is one.
/// </summary>
public class PhoneAppController : BaseJellyfinApiController
{
    private const string AppMediaType = "application/vnd.android.package-archive";

    private readonly string _ownFolder;
    private readonly string _includedFolder;
    private readonly ILogger<PhoneAppController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneAppController"/> class.
    /// </summary>
    /// <param name="paths">Instance of the <see cref="IServerApplicationPaths"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{PhoneAppController}"/> interface.</param>
    public PhoneAppController(IServerApplicationPaths paths, ILogger<PhoneAppController> logger)
    {
        _ownFolder = Path.Combine(paths.ProgramDataPath, "phone-app");
        _includedFolder = Path.Combine(paths.ProgramSystemPath, "phone-app");
        _logger = logger;
    }

    /// <summary>
    /// Tells which version of the Android app this server gives to people.
    /// </summary>
    /// <response code="200">The app returned.</response>
    /// <response code="404">This server has no app.</response>
    /// <returns>The app.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PhoneAppDto>> GetPhoneApp()
    {
        var stored = await ReadAsync().ConfigureAwait(false);
        return stored is null ? NotFound() : stored.App;
    }

    /// <summary>
    /// Gets the file of the Android app. The short address is for people who type it with the remote control of a TV.
    /// </summary>
    /// <response code="200">The file returned.</response>
    /// <response code="404">This server has no app.</response>
    /// <returns>The file.</returns>
    [HttpGet("File")]
    [HttpGet("/app.apk", Name = "GetPhoneAppByShortAddress", Order = 1)]
    [HttpHead("/app.apk", Name = "HeadPhoneApp")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesFile(AppMediaType)]
    public async Task<ActionResult> GetPhoneAppFile()
    {
        var stored = await ReadAsync().ConfigureAwait(false);
        return stored is null ? NotFound() : PhysicalFile(stored.File, AppMediaType, $"PipFlick-{stored.App.Version}.apk", true);
    }

    /// <summary>
    /// Tells Android that links to this server may open in the app.
    /// </summary>
    /// <response code="200">The app returned.</response>
    /// <response code="404">This server has no app.</response>
    /// <returns>The file Android looks for.</returns>
    [HttpGet("/.well-known/assetlinks.json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<ActionResult> GetAssetLinks()
    {
        var stored = await ReadAsync().ConfigureAwait(false);
        if (stored is null || stored.Certificates.Count == 0)
        {
            return NotFound();
        }

        var links = new[]
        {
            new Dictionary<string, object>
            {
                ["relation"] = new[] { "delegate_permission/common.handle_all_urls" },
                ["target"] = new Dictionary<string, object>
                {
                    ["namespace"] = "android_app",
                    ["package_name"] = stored.App.Package,
                    ["sha256_cert_fingerprints"] = stored.Certificates
                }
            }
        };
        return Content(JsonSerializer.Serialize(links), MediaTypeNames.Application.Json);
    }

    private Task<StoredApp?> ReadAsync()
        => ReadAsync(System.IO.File.Exists(Path.Combine(_ownFolder, "app.json")) ? _ownFolder : _includedFolder);

    private async Task<StoredApp?> ReadAsync(string folder)
    {
        try
        {
            var json = await System.IO.File.ReadAllTextAsync(Path.Combine(folder, "app.json")).ConfigureAwait(false);
            var stored = JsonSerializer.Deserialize<StoredApp>(json);
            if (stored is null)
            {
                return null;
            }

            // Only a name, so that it never leads out of the folder
            stored.File = Path.Combine(folder, Path.GetFileName(stored.File));
            var info = new FileInfo(stored.File);
            if (info.Exists)
            {
                stored.App.Size = info.Length;
                return stored;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // A server that was not installed as a package has none
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "The Android app cannot be given to people");
        }

        return null;
    }

    private sealed class StoredApp
    {
        public PhoneAppDto App { get; set; } = new();

        /// <summary>
        /// Gets or sets the name of the file next to app.json.
        /// </summary>
        public string File { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the SHA-256 fingerprints of the keys the app is signed with.
        /// </summary>
        public IReadOnlyList<string> Certificates { get; set; } = [];
    }
}
