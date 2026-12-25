namespace soundapp
{
    public class LibraryItem
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public string? CoverUrl { get; set; }
        public int TrackCount { get; set; }
        public bool IsFavorites { get; set; }
        public int LocalPlaylistId { get; set; }
    }

    public class DisplayTrackRow
    {
        public int Index { get; set; }
        public int LocalItemId { get; set; }
        public string SongTitle { get; set; } = "";
        public string ArtistName { get; set; } = "";
        public string AlbumOrSource { get; set; } = "";
        public string DurationText { get; set; } = "";
        public string UrlOrQuery { get; set; } = "";
        public string? SafeThumbnailUrl { get; set; }
        public bool IsCurrentlyPlaying { get; set; }
        public bool IsFavorited { get; set; }
        public bool CanRemoveFromPlaylist { get; set; }
    }

    public class LocalMusicFolder
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string FolderPath { get; set; } = "";
        public string FolderName => System.IO.Path.GetFileName(FolderPath.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : FolderPath;
        public int TrackCount { get; set; }
    }
}
