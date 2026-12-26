using System.Collections.Generic;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Microsoft.Data.Sqlite;

#pragma warning disable CA2100 // SQL commands use only internal constants and safe parameterized queries

namespace Jellyfin.Plugin.YouTubeAudio.Services;

/// <content>
/// The watched playlists, and the videos each one has already dealt with.
/// </content>
public sealed partial class QueueDatabase
{
    // One row per playlist and kind, and one per video a watch queued or was told to pass over, so none is queued twice.
    private const string WatchSchema = @"
            CREATE TABLE IF NOT EXISTS PlaylistWatches (
                Id TEXT PRIMARY KEY,
                PlaylistId TEXT NOT NULL,
                Name TEXT NOT NULL,
                Kind INTEGER NOT NULL DEFAULT 0,
                Enabled INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL,
                CheckedAt TEXT,
                LastQueued INTEGER NOT NULL DEFAULT 0,
                Error TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS idx_watch_playlist_kind ON PlaylistWatches(PlaylistId, Kind);
            CREATE TABLE IF NOT EXISTS PlaylistWatchVideos (
                WatchId TEXT NOT NULL,
                VideoId TEXT NOT NULL,
                PRIMARY KEY (WatchId, VideoId)
            );
        ";

    /// <summary>
    /// Gets the watched playlists, by name.
    /// </summary>
    public List<PlaylistWatch> GetWatches()
        => ExecuteRead(
            () =>
            {
                var watches = new List<PlaylistWatch>();
                using var cmd = _connection!.CreateCommand();
                cmd.CommandText = "SELECT Id, PlaylistId, Name, Kind, Enabled, CreatedAt, CheckedAt, LastQueued, Error FROM PlaylistWatches ORDER BY Name COLLATE NOCASE, Kind";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    watches.Add(new PlaylistWatch
                    {
                        Id = reader.GetString(0),
                        PlaylistId = reader.GetString(1),
                        Name = reader.GetString(2),
                        Kind = (MediaKind)reader.GetInt32(3),
                        Enabled = reader.GetInt32(4) != 0,
                        CreatedAt = reader.GetString(5),
                        CheckedAt = reader.IsDBNull(6) ? null : reader.GetString(6),
                        LastQueued = reader.GetInt32(7),
                        Error = reader.IsDBNull(8) ? null : reader.GetString(8)
                    });
                }

                return watches;
            },
            new List<PlaylistWatch>());

    /// <summary>
    /// Adds a watch, or saves the one with its ID.
    /// </summary>
    /// <param name="watch">The watch.</param>
    public void SaveWatch(PlaylistWatch watch)
    {
        lock (_writeLock)
        {
            ThrowIfDisposed();
            EnsureConnection();

            using var cmd = _connection!.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO PlaylistWatches (Id, PlaylistId, Name, Kind, Enabled, CreatedAt, CheckedAt, LastQueued, Error)
                VALUES (@Id, @PlaylistId, @Name, @Kind, @Enabled, @CreatedAt, @CheckedAt, @LastQueued, @Error)
                ON CONFLICT(Id) DO UPDATE SET PlaylistId = @PlaylistId, Name = @Name, Kind = @Kind, Enabled = @Enabled,
                    CheckedAt = @CheckedAt, LastQueued = @LastQueued, Error = @Error";
            cmd.Parameters.AddWithValue("@Id", watch.Id);
            cmd.Parameters.AddWithValue("@PlaylistId", watch.PlaylistId);
            cmd.Parameters.AddWithValue("@Name", watch.Name);
            cmd.Parameters.AddWithValue("@Kind", (int)watch.Kind);
            cmd.Parameters.AddWithValue("@Enabled", watch.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("@CreatedAt", watch.CreatedAt);
            cmd.Parameters.AddWithValue("@CheckedAt", (object?)watch.CheckedAt ?? System.DBNull.Value);
            cmd.Parameters.AddWithValue("@LastQueued", watch.LastQueued);
            cmd.Parameters.AddWithValue("@Error", (object?)watch.Error ?? System.DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Deletes a watch and what it remembers. Queued items and library files stay.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    public void DeleteWatch(string id)
    {
        lock (_writeLock)
        {
            ThrowIfDisposed();
            EnsureConnection();

            using var transaction = _connection!.BeginTransaction();
            ExecuteForWatch("DELETE FROM PlaylistWatchVideos WHERE WatchId = @Id", id, transaction);
            ExecuteForWatch("DELETE FROM PlaylistWatches WHERE Id = @Id", id, transaction);
            transaction.Commit();
        }
    }

    /// <summary>
    /// Gets the IDs of the videos a watch has already dealt with.
    /// </summary>
    /// <param name="watchId">The watch ID.</param>
    /// <returns>The video IDs.</returns>
    /// <exception cref="SqliteException">The list could not be read. Taking that for an empty one would queue the whole playlist.</exception>
    public HashSet<string> GetWatchVideos(string watchId)
    {
        lock (_writeLock)
        {
            ThrowIfDisposed();
            EnsureConnection();

            var videos = new HashSet<string>(System.StringComparer.Ordinal);
            using var cmd = _connection!.CreateCommand();
            cmd.CommandText = "SELECT VideoId FROM PlaylistWatchVideos WHERE WatchId = @Id";
            cmd.Parameters.AddWithValue("@Id", watchId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                videos.Add(reader.GetString(0));
            }

            return videos;
        }
    }

    /// <summary>
    /// Remembers videos a watch has dealt with.
    /// </summary>
    /// <param name="watchId">The watch ID.</param>
    /// <param name="videoIds">The YouTube video IDs.</param>
    /// <param name="replace">Whether to forget the videos it remembered before, for a watch that changed to another playlist.</param>
    public void AddWatchVideos(string watchId, IEnumerable<string> videoIds, bool replace = false)
    {
        lock (_writeLock)
        {
            ThrowIfDisposed();
            EnsureConnection();

            using var transaction = _connection!.BeginTransaction();
            if (replace)
            {
                ExecuteForWatch("DELETE FROM PlaylistWatchVideos WHERE WatchId = @Id", watchId, transaction);
            }

            using var cmd = _connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "INSERT OR IGNORE INTO PlaylistWatchVideos (WatchId, VideoId) VALUES (@Id, @VideoId)";
            cmd.Parameters.AddWithValue("@Id", watchId);
            var video = cmd.Parameters.Add("@VideoId", SqliteType.Text);
            foreach (var videoId in videoIds)
            {
                video.Value = videoId;
                cmd.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    private void ExecuteForWatch(string sql, string id, SqliteTransaction transaction)
    {
        using var cmd = _connection!.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.ExecuteNonQuery();
    }
}
