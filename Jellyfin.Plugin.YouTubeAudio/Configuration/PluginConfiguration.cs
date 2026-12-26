using System.Collections.Generic;
using Jellyfin.Plugin.YouTubeAudio.Models;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.YouTubeAudio.Configuration;

/// <summary>
/// Configuration settings for the YouTube plugin.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets an optional override path for the yt-dlp binary.
    /// When empty, the plugin downloads and updates its own copy in the plugin folder, and only
    /// falls back to a system install when that download is impossible.
    /// </summary>
    public string YtDlpPath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether songs can be downloaded.</summary>
    public bool AudioEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether videos can be downloaded.</summary>
    public bool VideoEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each song is imported once it is downloaded, with the details found for it.
    /// When false, it waits in Import.
    /// </summary>
    public bool AutoImportAudio { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each video is imported once it is downloaded, with the details YouTube gives.
    /// When false, it waits in Import.
    /// </summary>
    public bool AutoImportVideo { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each song an approved user queued is imported once it is downloaded.
    /// When false, it waits in Import.
    /// </summary>
    public bool AutoImportUserAudio { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each video an approved user queued is imported once it is downloaded.
    /// When false, it waits in Import.
    /// </summary>
    public bool AutoImportUserVideo { get; set; }

    /// <summary>Gets or sets the preferred audio format for downloads.</summary>
    public AudioFormat AudioFormat { get; set; } = AudioFormat.Opus;

    /// <summary>Gets or sets the selected Jellyfin music library ID.</summary>
    public string MusicLibraryId { get; set; } = string.Empty;

    /// <summary>Gets or sets the resolved filesystem path of the selected music library.</summary>
    public string MusicLibraryPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether duplicate files should be replaced during import.
    /// When false, files that already exist at the destination are skipped.
    /// </summary>
    public bool ReplaceDuplicates { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether downloads are looked up in Apple's music catalog
    /// to fill in the album, album artist, release year, track number and genre.
    /// </summary>
    public bool LookUpCatalogMetadata { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the album cover from Apple's catalog is embedded
    /// in downloaded files.
    /// </summary>
    public bool EmbedCoverArt { get; set; } = true;

    /// <summary>
    /// Gets or sets the order of the text lines a generated cover can show, comma-separated:
    /// Artist, Album and Year. A string rather than a list, since Jellyfin's settings file
    /// would add a list's defaults to the saved items again on every load.
    /// </summary>
    public string GeneratedCoverTextOrder { get; set; } = "Album,Artist,Year";

    /// <summary>Gets or sets which of those lines a generated cover shows, comma-separated.</summary>
    public string GeneratedCoverText { get; set; } = "Album";

    /// <summary>
    /// Gets or sets what a generated cover's colours are drawn from: Album, AlbumYear or
    /// AlbumArtistYear. The same value always gives the same colours.
    /// </summary>
    public string GeneratedCoverColors { get; set; } = "Album";

    /// <summary>Gets or sets the selected Jellyfin home video library ID.</summary>
    public string VideoLibraryId { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder videos are imported into: the selected library's folder, or one inside it.</summary>
    public string VideoLibraryPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether a video replaces the one of the same name in the library.
    /// When false, it is not queued.
    /// </summary>
    public bool ReplaceDuplicateVideos { get; set; }

    /// <summary>Gets or sets the file type videos are saved as.</summary>
    public VideoContainer VideoContainer { get; set; } = VideoContainer.Mp4;

    /// <summary>Gets or sets the highest video resolution to download, as a height in pixels, or 0 for the best there is.</summary>
    public int VideoMaxHeight { get; set; } = 1080;

    /// <summary>Gets or sets the video format to prefer.</summary>
    public VideoCodec VideoCodec { get; set; } = VideoCodec.H264;

    /// <summary>Gets or sets the audio format to prefer in videos.</summary>
    public VideoAudioCodec VideoAudioCodec { get; set; } = VideoAudioCodec.Aac;

    /// <summary>Gets or sets a value indicating whether a video's chapters are kept in the file.</summary>
    public bool EmbedVideoChapters { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a frame of the video is saved beside it as its poster.</summary>
    public bool SaveVideoPoster { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the title, date, channel and description are saved beside the video.</summary>
    public bool SaveVideoNfo { get; set; } = true;

    /// <summary>Gets or sets which subtitles are saved beside the video.</summary>
    public SubtitleMode VideoSubtitles { get; set; } = SubtitleMode.Off;

    /// <summary>Gets or sets the subtitle languages, comma-separated, such as "en, es".</summary>
    public string VideoSubtitleLanguages { get; set; } = "en";

    /// <summary>Gets or sets what is done with sponsored parts.</summary>
    public SponsorBlockMode VideoSponsorBlock { get; set; } = SponsorBlockMode.Off;

    /// <summary>
    /// Gets or sets an optional override for the cache directory.
    /// When empty, defaults to {IApplicationPaths.DataPath}/youtubeaudio.
    /// </summary>
    public string CacheDirectoryOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the ids of non-admin users approved to submit links for audio.
    /// Approved users can queue downloads but cannot import into the library.
    /// </summary>
    public List<string> ApprovedUserIds { get; set; } = new();

    /// <summary>Gets or sets the ids of non-admin users approved to submit links for video.</summary>
    public List<string> ApprovedVideoUserIds { get; set; } = new();

    /// <summary>
    /// Gets or sets the most videos an approved user may queue from one playlist link; larger
    /// playlists are refused. 0 means no limit. Administrators are never limited.
    /// </summary>
    public int MaxPublicPlaylistItems { get; set; } = 200;
}
