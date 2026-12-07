using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Playlists;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for deciding which songs go into a user's Jellyfin playlist.
/// </summary>
public class PlaylistSyncTests
{
    private static readonly Guid _clairDeLuneAlbum = Guid.NewGuid();
    private static readonly Guid _clairDeLuneSingle = Guid.NewGuid();
    private static readonly Guid _furElise = Guid.NewGuid();

    private static List<LibraryTrack> Library() =>
    [
        new() { ItemId = _clairDeLuneSingle, Title = "Clair de lune", Artist = "Lang Lang", AlbumArtist = "Lang Lang", Album = "Clair de lune" },
        new() { ItemId = _clairDeLuneAlbum, Title = "Clair de lune", Artist = "Lang Lang", AlbumArtist = "Lang Lang", Album = "Piano Book" },
        new() { ItemId = _furElise, Title = "Für Elise", Artist = "Lang Lang", AlbumArtist = "Lang Lang", Album = "Piano Book" }
    ];

    private static PlaylistEntry Entry(int position, string artist, string title)
        => new() { Position = position, SongKey = TrackMetadataCleaner.SongKey(artist, title), Artist = artist, Title = title };

    [Fact]
    public void BuildLibraryIndex_PrefersTheAlbumVersion()
    {
        var index = PlaylistSyncService.BuildLibraryIndex(Library());

        Assert.Equal(_clairDeLuneAlbum, index[TrackMetadataCleaner.SongKey("Lang Lang", "Clair de lune")]);
    }

    [Fact]
    public void PlanAdditions_AddsAvailableSongsInOrderAndSkipsOnesThePlaylistHas()
    {
        var index = PlaylistSyncService.BuildLibraryIndex(Library());
        var pending = new[]
        {
            Entry(2, "Lang Lang", "Für Elise"),
            Entry(0, "Lang Lang", "Clair de lune"),
            Entry(1, "Lang Lang", "Gymnopédie No. 1"),
            Entry(3, "Lang Lang", "Rêverie")
        };
        var inPlaylist = new HashSet<string> { TrackMetadataCleaner.SongKey("Lang Lang", "Rêverie") };

        var (itemIds, doneKeys) = PlaylistSyncService.PlanAdditions(pending, index, inPlaylist);

        // Gymnopédie is not downloaded yet, so it stays pending; Rêverie is already there.
        Assert.Equal([_clairDeLuneAlbum, _furElise], itemIds);
        Assert.Equal(3, doneKeys.Count);
        Assert.DoesNotContain(TrackMetadataCleaner.SongKey("Lang Lang", "Gymnopédie No. 1"), doneKeys);
    }

    [Fact]
    public void PlanAdditions_TreatsAnyVersionInThePlaylistAsPresent()
    {
        // The playlist already holds the song under a "feat."-titled older import.
        var index = PlaylistSyncService.BuildLibraryIndex(
            [new LibraryTrack { ItemId = Guid.NewGuid(), Title = "Hungarian Rhapsody No. 2", Artist = "Lang Lang", Album = "Hungarian Rhapsody No. 2" }]);
        var inPlaylist = new HashSet<string> { TrackMetadataCleaner.SongKey("Lang Lang", "Hungarian Rhapsody No. 2 (feat. Yuja Wang)") };

        var (itemIds, doneKeys) = PlaylistSyncService.PlanAdditions([Entry(0, "Lang Lang", "Hungarian Rhapsody No. 2")], index, inPlaylist);

        Assert.Empty(itemIds);
        Assert.Single(doneKeys);
    }

    [Fact]
    public void BuildPlaylistEntries_ListsEachSongOnceInOrder()
    {
        var content = PlaylistImportService.DecodeText(File.ReadAllBytes(Path.Combine("TestData", "AppleMusicLibrary.xml")));
        var sundayMix = new AppleMusicLibrarySource().Parse("Library.xml", content).Single(p => p.Name == "Sunday Mix");

        var entries = PlaylistImportService.BuildPlaylistEntries(sundayMix);

        Assert.Equal(sundayMix.Tracks.Count, entries.Count);
        Assert.Equal(Enumerable.Range(0, entries.Count), entries.Select(e => e.Position));
        // "feat." is moved out of the title, as for queued tracks.
        Assert.Contains(entries, e => e.Artist == "Lang Lang" && e.Title == "Hungarian Rhapsody No. 2");
    }

    [Fact]
    public void LibraryExport_MarksOnlyTheWholeLibraryAsLibrary()
    {
        var content = PlaylistImportService.DecodeText(File.ReadAllBytes(Path.Combine("TestData", "AppleMusicLibrary.xml")));
        var playlists = new AppleMusicLibrarySource().Parse("Library.xml", content);

        Assert.Equal(["Entire Library"], playlists.Where(p => p.IsLibrary).Select(p => p.Name));
    }

    // MARK: Ordering

    [Fact]
    public void PlanOrder_PutsSourceSongsInSourceOrderAndLeavesUserSongsInPlace()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), mine = Guid.NewGuid();
        var current = new List<(Guid Id, string? Key)> { (c, "c"), (mine, "mine"), (a, "a"), (b, "b") };
        var positions = new Dictionary<string, int> { ["a"] = 0, ["b"] = 1, ["c"] = 2 };

        var desired = PlaylistSyncService.PlanOrder(current, positions);

        // Slots 0, 2, 3 hold source songs and are refilled a, b, c; the user's song stays at 1.
        Assert.Equal([a, mine, b, c], desired);
    }

    [Fact]
    public void PlanOrder_LeavesAnOrderedPlaylistUnchanged()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var current = new List<(Guid Id, string? Key)> { (a, "a"), (b, "b") };

        Assert.Equal([a, b], PlaylistSyncService.PlanOrder(current, new Dictionary<string, int> { ["a"] = 0, ["b"] = 1 }));
    }

    // MARK: Stopping

    /// <summary>
    /// A sync the timer starts after the service stopped does nothing.
    /// True: a server shutdown never races a playlist sync.
    /// False: a sync could keep reading the library and writing playlists while the server stops.
    /// </summary>
    [Fact]
    public async Task ScheduledSync_AfterStop_DoesNotReadTheLibrary()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yta-sync-{Guid.NewGuid():N}");
        var paths = Substitute.For<IApplicationPaths>();
        paths.DataPath.Returns(root);
        var libraryManager = Substitute.For<ILibraryManager>();
        libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns(new List<BaseItem>());
        var library = new LibraryService(libraryManager, Substitute.For<ILibraryMonitor>(), NullLogger<LibraryService>.Instance);
        using var provider = new QueueDatabaseProvider(NullLoggerFactory.Instance, paths);
        var target = provider.Database.GetOrCreatePlaylistTarget(Guid.NewGuid().ToString("N"), "Mix", null);
        provider.Database.AddPlaylistEntries(target.Id, [Entry(0, "Lang Lang", "Für Elise")]);
        using var service = new PlaylistSyncService(libraryManager, Substitute.For<IPlaylistManager>(), Substitute.For<IUserManager>(), library, provider, NullLogger<PlaylistSyncService>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        try
        {
            await service.RunScheduledSyncAsync();

            libraryManager.DidNotReceive().GetItemList(Arg.Any<InternalItemsQuery>());
        }
        finally
        {
            provider.Dispose();
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Stopping the service waits for a sync that is still reading the library, then the sync ends.
    /// True: the server disposes the playlists and the service only after the sync lets go of them.
    /// False: a sync could write playlists while the server disposes them, and log an error at every shutdown.
    /// </summary>
    [Fact]
    public async Task Stop_WhileSyncRuns_WaitsForTheSyncToEnd()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yta-sync-{Guid.NewGuid():N}");
        var paths = Substitute.For<IApplicationPaths>();
        paths.DataPath.Returns(root);
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var libraryManager = Substitute.For<ILibraryManager>();
        libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns(_ =>
        {
            reading.Set();
            release.Wait();
            return new List<BaseItem>();
        });
        var library = new LibraryService(libraryManager, Substitute.For<ILibraryMonitor>(), NullLogger<LibraryService>.Instance);
        using var provider = new QueueDatabaseProvider(NullLoggerFactory.Instance, paths);
        var target = provider.Database.GetOrCreatePlaylistTarget(Guid.NewGuid().ToString("N"), "Mix", null);
        provider.Database.AddPlaylistEntries(target.Id, [Entry(0, "Lang Lang", "Für Elise")]);
        using var service = new PlaylistSyncService(libraryManager, Substitute.For<IPlaylistManager>(), Substitute.For<IUserManager>(), library, provider, NullLogger<PlaylistSyncService>.Instance);

        try
        {
            var sync = Task.Run(service.RunScheduledSyncAsync);
            Assert.True(reading.Wait(TimeSpan.FromSeconds(10)));

            var stop = service.StopAsync(CancellationToken.None);

            Assert.False(stop.IsCompleted);
            release.Set();
            await stop.WaitAsync(TimeSpan.FromSeconds(10));
            await sync.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            release.Set();
            provider.Dispose();
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Stopping the service gives up waiting for a running sync when the server stops waiting.
    /// True: a slow sync never holds the server's shutdown past its own limit.
    /// False: a stuck library read would hang the server's shutdown.
    /// </summary>
    [Fact]
    public async Task Stop_ServerStopsWaiting_ReturnsWhileSyncRuns()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yta-sync-{Guid.NewGuid():N}");
        var paths = Substitute.For<IApplicationPaths>();
        paths.DataPath.Returns(root);
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var libraryManager = Substitute.For<ILibraryManager>();
        libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns(_ =>
        {
            reading.Set();
            release.Wait();
            return new List<BaseItem>();
        });
        var library = new LibraryService(libraryManager, Substitute.For<ILibraryMonitor>(), NullLogger<LibraryService>.Instance);
        using var provider = new QueueDatabaseProvider(NullLoggerFactory.Instance, paths);
        var target = provider.Database.GetOrCreatePlaylistTarget(Guid.NewGuid().ToString("N"), "Mix", null);
        provider.Database.AddPlaylistEntries(target.Id, [Entry(0, "Lang Lang", "Für Elise")]);
        using var service = new PlaylistSyncService(libraryManager, Substitute.For<IPlaylistManager>(), Substitute.For<IUserManager>(), library, provider, NullLogger<PlaylistSyncService>.Instance);
        var sync = Task.Run(service.RunScheduledSyncAsync);

        try
        {
            Assert.True(reading.Wait(TimeSpan.FromSeconds(10)));
            using var serverWait = new CancellationTokenSource();
            var stop = service.StopAsync(serverWait.Token);

            await serverWait.CancelAsync();

            await stop.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(sync.IsCompleted);
        }
        finally
        {
            release.Set();
            await sync.WaitAsync(TimeSpan.FromSeconds(10));
            provider.Dispose();
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    // MARK: Abandoned songs

    [Fact]
    public void IsAbandoned_OnlyWhenNotInLibraryQueueOrAwaitingScan()
    {
        var now = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
        var library = new Dictionary<string, Guid> { ["in|library"] = Guid.NewGuid() };
        var queue = new HashSet<string> { "in|queue" };

        Assert.False(PlaylistSyncService.IsAbandoned(new PlaylistEntry { SongKey = "in|library" }, library, queue, now));
        Assert.False(PlaylistSyncService.IsAbandoned(new PlaylistEntry { SongKey = "in|queue" }, library, queue, now));
        Assert.False(PlaylistSyncService.IsAbandoned(new PlaylistEntry { SongKey = "just|imported", ImportedAt = now.AddMinutes(-5).ToString("o") }, library, queue, now));
        Assert.True(PlaylistSyncService.IsAbandoned(new PlaylistEntry { SongKey = "long|ago", ImportedAt = now.AddHours(-2).ToString("o") }, library, queue, now));
        Assert.True(PlaylistSyncService.IsAbandoned(new PlaylistEntry { SongKey = "failed|download" }, library, queue, now));
    }
}
