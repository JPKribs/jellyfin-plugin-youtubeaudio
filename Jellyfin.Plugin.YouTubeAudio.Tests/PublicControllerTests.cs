using System;
using System.IO;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Api;
using Jellyfin.Plugin.YouTubeAudio.Models;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for who may use the approved-user download page.
/// </summary>
[Collection("Plugin")]
public sealed class PublicControllerTests
{
    private readonly IUserManager _users = Substitute.For<IUserManager>();
    private readonly PluginConfiguration _config = new() { VideoEnabled = true };

    public PublicControllerTests()
    {
        var paths = Substitute.For<IApplicationPaths>();
        paths.PluginConfigurationsPath.Returns(Path.Combine(Path.GetTempPath(), $"yta-cfg-{Guid.NewGuid():N}"));
        var plugin = new Plugin(paths, Substitute.For<IXmlSerializer>(), NullLogger<Plugin>.Instance);
        plugin.UpdateConfiguration(_config);
    }

    [Fact]
    public void SignedOutOrUnknownUsers_AreRefused()
    {
        Assert.Equal((false, false, false), Controller(null).CheckAccess());
        Assert.Equal((false, false, false), Controller("not-a-guid").CheckAccess());
        Assert.Equal((false, false, false), Controller(Guid.NewGuid().ToString()).CheckAccess());
    }

    [Fact]
    public void Administrators_AreAlwaysAllowed_AndMarkedAsSuch()
    {
        var admin = User("admin", isAdmin: true);

        Assert.Equal((true, true, true), Controller(admin.Id.ToString()).CheckAccess());
    }

    [Theory]
    [InlineData("N")]
    [InlineData("D")]
    public void ApprovedUsers_AreAllowed_WhicheverWayTheIdWasSaved(string format)
    {
        var listener = User("listener");
        _config.ApprovedUserIds.Add(listener.Id.ToString(format).ToUpperInvariant());

        Assert.Equal((true, false, false), Controller(listener.Id.ToString("N")).CheckAccess());
        Assert.True(Controller(listener.Id.ToString("D")).CheckAccess().Audio);
    }

    /// <summary>
    /// Approval for video is its own list, checked on the server for every submit.
    /// True: a user approved for video only may submit video and is told so.
    /// False: the same user submitting audio, or an audio user submitting video, is refused.
    /// </summary>
    [Fact]
    public async Task Submit_KindTheUserIsNotApprovedFor_IsForbidden()
    {
        var watcher = User("watcher");
        var listener = User("listener");
        _config.ApprovedVideoUserIds.Add(watcher.Id.ToString("N"));
        _config.ApprovedUserIds.Add(listener.Id.ToString("N"));

        Assert.Equal((false, true, false), Controller(watcher.Id.ToString("N")).CheckAccess());
        var info = Assert.IsType<OkObjectResult>(Controller(watcher.Id.ToString("N")).Info());
        Assert.Equal("{ Approved = True, Audio = False, Video = True }", info.Value!.ToString());

        var audio = new SubmitRequest { Url = "https://youtu.be/abc", Artist = "A", Album = "B", Year = 2018 };
        var video = new SubmitRequest { Url = "https://youtu.be/abc", Kind = MediaKind.Video };
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(await Controller(watcher.Id.ToString("N")).Submit(audio, CancellationToken.None)).StatusCode);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(await Controller(listener.Id.ToString("N")).Submit(video, CancellationToken.None)).StatusCode);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(Controller(watcher.Id.ToString("N")).Artists("a").Result).StatusCode);
    }

    [Fact]
    public void UsersWhoAreNotApproved_AreRefused()
    {
        var listener = User("listener");
        _config.ApprovedUserIds.Add(Guid.NewGuid().ToString("N"));

        Assert.Equal((false, false, false), Controller(listener.Id.ToString()).CheckAccess());
        var result = Controller(listener.Id.ToString()).Info();
        Assert.Equal("{ Approved = False, Audio = False, Video = False }", Assert.IsType<OkObjectResult>(result).Value!.ToString());
    }

    /// <summary>
    /// A kind that is off in Settings is refused to everyone, and its approved users no longer open the page.
    /// True: neither an administrator nor an approved user may submit it.
    /// False: turning video off leaves the user page downloading it.
    /// </summary>
    [Fact]
    public void KindThatIsOff_IsRefusedToEveryone()
    {
        var admin = User("admin", isAdmin: true);
        var watcher = User("watcher");
        _config.ApprovedVideoUserIds.Add(watcher.Id.ToString("N"));
        Assert.True(YouTubePublicController.DownloadPage.Allows(watcher.Id, false));

        _config.VideoEnabled = false;

        Assert.Equal((true, false, true), Controller(admin.Id.ToString()).CheckAccess());
        Assert.Equal((false, false, false), Controller(watcher.Id.ToString()).CheckAccess());
        Assert.False(YouTubePublicController.DownloadPage.Allows(watcher.Id, false));
        Assert.True(YouTubePublicController.DownloadPage.Allows(admin.Id, true));
    }

    /// <summary>
    /// The page has one address, its app's folder, which every other spelling leads to under a base path too.
    /// True: the older address and any other case redirect to it.
    /// False: a shared link breaks, or the installed app opens outside its folder.
    /// </summary>
    [Theory]
    [InlineData("/YouTube")]
    [InlineData("/YouTube/")]
    [InlineData("/youtube")]
    public void Page_OtherAddresses_LeadToTheAppFolder(string path)
    {
        var controller = Controller(null);
        controller.Request.PathBase = "/jellyfin";
        controller.Request.Path = path;

        Assert.Equal("/jellyfin/youtube/", Assert.IsType<RedirectResult>(controller.Page()).Url);
        Assert.Equal("/jellyfin/youtube/", Assert.IsType<RedirectResult>(controller.DownloadAddress()).Url);
    }

    /// <summary>
    /// A browser can install the page.
    /// True: the manifest names icons the plugin serves, one of them maskable.
    /// False: an icon is missing from the build, so the app cannot be installed.
    /// </summary>
    [Fact]
    public void InstalledApp_HasItsManifestAndIcons()
    {
        var controller = Controller(null);
        var manifest = Assert.IsType<ContentResult>(controller.WebManifest()).Content!;
        Assert.Contains("maskable", manifest, StringComparison.Ordinal);
        foreach (var name in new[] { "youtube-180.png", "youtube-192.png", "youtube-512.png", "youtube-maskable-512.png" })
        {
            Assert.IsType<FileStreamResult>(controller.AppIcon(name)).FileStream.Dispose();
            Assert.True(name == "youtube-180.png" || manifest.Contains("icons/" + name, StringComparison.Ordinal));
        }

        Assert.IsType<NotFoundResult>(controller.AppIcon("../youtubeaudio.js"));
    }

    private User User(string name, bool isAdmin = false)
    {
        var user = new User(name, "Jellyfin.Server.Implementations.Users.DefaultAuthenticationProvider", "Jellyfin.Server.Implementations.Users.DefaultPasswordResetProvider")
        {
            Id = Guid.NewGuid()
        };
        user.SetPermission(PermissionKind.IsAdministrator, isAdmin);
        _users.GetUserById(user.Id).Returns(user);
        return user;
    }

    private YouTubePublicController Controller(string? userIdClaim)
    {
        var controller = new YouTubePublicController(null!, null!, null!, null!, _users, Substitute.For<IServerApplicationPaths>(), Substitute.For<IAuthorizationContext>(), NullLogger<YouTubePublicController>.Instance);
        var identity = userIdClaim == null ? new ClaimsIdentity() : new ClaimsIdentity([new Claim("Jellyfin-UserId", userIdClaim)], "Test");
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        return controller;
    }
}
