using System;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for the queue database schema and the playlist-import columns.
/// </summary>
public sealed class QueueDatabaseTests : IDisposable
{
    private readonly string _dataPath = Path.Combine(Path.GetTempPath(), $"yta-db-{Guid.NewGuid():N}");

    public QueueDatabaseTests() => Directory.CreateDirectory(_dataPath);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dataPath, recursive: true);
    }

    private QueueDatabase Open() => new(NullLogger<QueueDatabase>.Instance, _dataPath);

    private static QueueItem NewItem(string url = "") => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Url = url,
        Title = "Clair de lune",
        UserTitled = true,
        FileName = "a.opus",
        CreatedAt = "2026-10-11T00:00:00Z",
        UpdatedAt = "2026-10-11T00:00:00Z",
        Artist = "Lang Lang",
        Source = "applemusic",
        SourceTrack = new PlaylistTrack { Title = "Clair de lune", Artist = "Lang Lang", TrackNumber = 3, DurationSeconds = 408 }
    };

    [Fact]
    public void PlaylistTrack_RoundTripsAndResolvedUrlIsRecorded()
    {
        using var db = Open();
        var item = NewItem();
        db.AddItem(item);

        db.UpdateResolvedUrl(item.Id, "https://www.youtube.com/watch?v=85aTjlh66WA", "Length differs by 5s");

        var read = db.GetItemById(item.Id)!;
        Assert.Equal("applemusic", read.Source);
        Assert.Equal(3, read.SourceTrack!.TrackNumber);
        Assert.Equal(408, read.SourceTrack.DurationSeconds);
        Assert.Equal("https://www.youtube.com/watch?v=85aTjlh66WA", read.Url);
        Assert.Equal("Length differs by 5s", read.MatchNote);
    }

    [Fact]
    public void Migration_FromV3_AddsPlaylistColumnsAndKeepsRows()
    {
        var dbPath = Path.Combine(_dataPath, "youtubeaudio", "queue.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE QueueItems (
                    Id TEXT PRIMARY KEY, Url TEXT NOT NULL, Title TEXT, FileName TEXT NOT NULL,
                    Status INTEGER NOT NULL DEFAULT 0, ErrorMessage TEXT, CreatedAt TEXT NOT NULL,
                    UpdatedAt TEXT NOT NULL, Artist TEXT, Album TEXT, Year INTEGER,
                    UserTitled INTEGER NOT NULL DEFAULT 0);
                INSERT INTO QueueItems (Id, Url, FileName, CreatedAt, UpdatedAt)
                VALUES ('old', 'https://youtu.be/abc', 'b.opus', '2026-01-01', '2026-01-01');
                PRAGMA user_version = 3;";
            cmd.ExecuteNonQuery();
        }

        using var db = Open();

        var old = db.GetItemById("old")!;
        Assert.Equal("https://youtu.be/abc", old.Url);
        Assert.Null(old.Source);
        Assert.Null(old.SourceTrack);

        var item = NewItem();
        db.AddItem(item);
        Assert.Equal("applemusic", db.GetItemById(item.Id)!.Source);
    }

    private string DbPath => Path.Combine(_dataPath, "youtubeaudio", "queue.db");

    private static long Scalar(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Execute(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void DatabaseFromBeforeTheReaderMarker_KeepsRowsAndVersion()
    {
        var item = NewItem();
        using (var db = Open())
        {
            db.AddItem(item);
        }

        // Make it look like a database from a build before the reader marker.
        Execute(DbPath, "DROP TABLE SchemaInfo");

        using (var db = Open())
        {
            Assert.NotNull(db.GetItemById(item.Id));
        }

        Assert.Equal(7, Scalar(DbPath, "PRAGMA user_version"));
        Assert.Equal(1, Scalar(DbPath, "SELECT Value FROM SchemaInfo WHERE Key = 'MinReaderVersion'"));
    }

    /// <summary>
    /// A version 5 queue gains the video columns in place, and a version 5 build can still use the result.
    /// True: its songs are still there as audio, and a video saves and reads back whole.
    /// False: songs are lost, or a row written without the new columns cannot be read.
    /// </summary>
    [Fact]
    public void Migration_FromV5_AddsVideoColumnsAndStaysReadableByV5()
    {
        var song = NewItem("https://youtu.be/abc");
        using (var db = Open())
        {
            db.AddItem(song);
        }

        Execute(DbPath, "ALTER TABLE QueueItems DROP COLUMN Kind; ALTER TABLE QueueItems DROP COLUMN Video; ALTER TABLE QueueItems DROP COLUMN FromUser; DROP TABLE PlaylistWatches; DROP TABLE PlaylistWatchVideos; PRAGMA user_version = 5");

        var video = NewItem("https://youtu.be/def");
        video.Kind = MediaKind.Video;
        video.Video = new VideoInfo { Channel = "Piano Channel", Options = new VideoOptions { Container = VideoContainer.Mkv, MaxHeight = 720 } };
        using (var db = Open())
        {
            Assert.Equal(MediaKind.Audio, db.GetItemById(song.Id)!.Kind);
            Assert.Null(db.GetItemById(song.Id)!.Video);
            db.AddItem(video);
            var read = db.GetItemById(video.Id)!;
            Assert.Equal(MediaKind.Video, read.Kind);
            Assert.Equal("Piano Channel", read.Video!.Channel);
            Assert.Equal(VideoContainer.Mkv, read.Video.Options.Container);
            Assert.Equal(720, read.Video.Options.MaxHeight);
        }

        // What a version 5 build runs: its own insert, which does not know the new columns.
        Execute(DbPath, "INSERT INTO QueueItems (Id, Url, FileName, CreatedAt, UpdatedAt) VALUES ('v5', 'https://youtu.be/ghi', 'c.opus', '2026-01-01', '2026-01-01')");
        Assert.True(Scalar(DbPath, "SELECT Value FROM SchemaInfo WHERE Key = 'MinReaderVersion'") <= 5);
        using (var db = Open())
        {
            Assert.Equal(MediaKind.Audio, db.GetItemById("v5")!.Kind);
            Assert.False(db.IsFromUser("v5"));
            db.MarkFromUser(["v5"]);
            Assert.True(db.IsFromUser("v5"));
            Assert.False(db.IsFromUser(song.Id));
            Assert.Empty(db.GetWatches());
        }
    }

    [Fact]
    public void NewerReadableDatabase_IsUsedUntouched()
    {
        var item = NewItem();
        using (var db = Open())
        {
            db.AddItem(item);
        }

        Execute(DbPath, "PRAGMA user_version = 9; UPDATE SchemaInfo SET Value = 4");

        using (var db = Open())
        {
            Assert.NotNull(db.GetItemById(item.Id));
        }

        Assert.Equal(9, Scalar(DbPath, "PRAGMA user_version"));
    }

    [Fact]
    public void NewerUnreadableDatabase_IsSetAsideAndReplaced()
    {
        var item = NewItem();
        using (var db = Open())
        {
            db.AddItem(item);
        }

        Execute(DbPath, "PRAGMA user_version = 9; UPDATE SchemaInfo SET Value = 8");

        using (var db = Open())
        {
            Assert.Null(db.GetItemById(item.Id));
        }

        Assert.Equal(7, Scalar(DbPath, "PRAGMA user_version"));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(DbPath)!, "queue.db.newer-*"), f => !f.EndsWith("-wal", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal));
    }

    // MARK: Watched playlists

    /// <summary>
    /// A watch and the videos it has dealt with are kept together, apart from every other watch.
    /// True: it reads back whole, its videos can be replaced, and deleting it leaves the other one alone.
    /// False: a deleted watch leaves its list behind, or one playlist hides another's videos.
    /// </summary>
    [Fact]
    public void Watches_SaveChangeAndDelete()
    {
        using var db = Open();
        var concerts = new PlaylistWatch { Id = "a", PlaylistId = "PL1", Name = "Concerts", Kind = MediaKind.Video, Enabled = true, CreatedAt = "2026-01-01T00:00:00Z" };
        var songs = new PlaylistWatch { Id = "b", PlaylistId = "PL1", Name = "Songs", Kind = MediaKind.Audio, Enabled = false, CreatedAt = "2026-01-01T00:00:00Z" };
        db.SaveWatch(concerts);
        db.SaveWatch(songs);
        db.AddWatchVideos("a", ["one", "two"], false);
        db.AddWatchVideos("a", ["two", "three"], false);
        db.AddWatchVideos("b", ["one"], false);

        concerts.LastQueued = 3;
        concerts.Error = "ErrorPlaylistUnavailable";
        db.SaveWatch(concerts);

        var read = db.GetWatches();
        Assert.Equal(["Concerts", "Songs"], read.Select(w => w.Name));
        Assert.Equal((MediaKind.Video, true, 3, "ErrorPlaylistUnavailable"), (read[0].Kind, read[0].Enabled, read[0].LastQueued, read[0].Error));
        Assert.Equal(["one", "three", "two"], db.GetWatchVideos("a").Order(StringComparer.Ordinal));
        db.AddWatchVideos("a", ["four"], true);
        Assert.Equal(["four"], db.GetWatchVideos("a"));

        db.DeleteWatch("a");
        Assert.Equal(["b"], db.GetWatches().Select(w => w.Id));
        Assert.Empty(db.GetWatchVideos("a"));
        Assert.Equal(["one"], db.GetWatchVideos("b"));
    }

    // MARK: Playlist targets

    private static PlaylistEntry Entry(string key, string title, int position = 0) => new() { SongKey = key, Title = title, Position = position };

    [Fact]
    public void PlaylistTarget_IsReusedForSameUserAndNameIgnoringCase()
    {
        using var db = Open();

        var first = db.GetOrCreatePlaylistTarget("user1", "Study Session", "applemusic");
        var again = db.GetOrCreatePlaylistTarget("user1", "study session", "applemusic");
        var otherUser = db.GetOrCreatePlaylistTarget("user2", "Study Session", "applemusic");

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Study Session", again.Name);
        Assert.NotEqual(first.Id, otherUser.Id);
    }

    [Fact]
    public void PlaylistEntries_ReimportAddsNewSongsAndTakesTheNewOrder()
    {
        using var db = Open();
        var target = db.GetOrCreatePlaylistTarget("user1", "Mix", null);

        Assert.Equal(2, db.AddPlaylistEntries(target.Id, [Entry("a|one", "One", 0), Entry("a|two", "Two", 1)]));
        db.MarkPlaylistEntriesAdded(target.Id, ["a|one"]);

        // The source playlist was re-ordered and gained a song.
        Assert.Equal(1, db.AddPlaylistEntries(target.Id, [Entry("a|three", "Three", 0), Entry("a|two", "Two", 1), Entry("a|one", "One", 2)]));

        var entries = db.GetPlaylistEntries(target.Id);
        Assert.Equal(["Three", "Two", "One"], entries.Select(e => e.Title));
        Assert.NotNull(entries.Single(e => e.Title == "One").AddedAt);
    }

    [Fact]
    public void PlaylistEntries_ImportMarkAndDeletion()
    {
        using var db = Open();
        var target = db.GetOrCreatePlaylistTarget("user1", "Mix", null);
        db.AddPlaylistEntries(target.Id, [Entry("a|one", "One", 0), Entry("a|two", "Two", 1)]);

        db.MarkPlaylistEntriesImported("a|one");
        Assert.NotNull(db.GetPlaylistEntries(target.Id).Single(e => e.Title == "One").ImportedAt);

        db.DeletePlaylistEntries(target.Id, ["a|two"]);
        Assert.Equal(["One"], db.GetPlaylistEntries(target.Id).Select(e => e.Title));
    }

    [Fact]
    public void PlaylistEntries_TrackPendingAndCanBeResetForAReplacedSong()
    {
        using var db = Open();
        var target = db.GetOrCreatePlaylistTarget("user1", "Mix", null);
        db.AddPlaylistEntries(target.Id, [Entry("a|one", "One"), Entry("a|two", "Two")]);

        db.MarkPlaylistEntriesAdded(target.Id, ["a|one"]);
        Assert.Equal(["Two"], db.GetPlaylistEntries(pendingOnly: true).Select(e => e.Title));

        db.ResetPlaylistEntriesForSong("a|one");
        Assert.Equal(2, db.GetPlaylistEntries(pendingOnly: true).Count);

        db.SetJellyfinPlaylistId(target.Id, "abc");
        Assert.Equal("abc", db.GetPlaylistTargets().Single().JellyfinPlaylistId);

        db.DeletePlaylistTarget(target.Id);
        Assert.Empty(db.GetPlaylistTargets());
        Assert.Empty(db.GetPlaylistEntries());
    }
}
