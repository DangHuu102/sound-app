using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using NAudio.Wave;

namespace soundapp
{
    public sealed class LocalAudioMetadata
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public TimeSpan Duration { get; set; } = TimeSpan.Zero;
        public bool HasEmbeddedCover { get; set; }
        public string FilePath { get; set; } = "";
    }

    /// <summary>
    /// Trình đọc thẻ nhạc cục bộ không phụ thuộc thư viện ngoài (ID3v2 cho MP3, Vorbis/Picture cho FLAC, ilst/covr cho M4A/MP4)
    /// kèm trích xuất ảnh bìa nhúng và thời lượng chính xác.
    /// </summary>
    public static class LocalMetadataReader
    {
        private static readonly ConcurrentDictionary<string, LocalAudioMetadata> _metaCache = new(StringComparer.OrdinalIgnoreCase);

        public static string BuildLocalArtUri(string filePath) => "localart://" + filePath;

        public static LocalAudioMetadata ReadMetadata(string filePath, bool includeDuration = true)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return new LocalAudioMetadata { FilePath = filePath ?? "" };

            long mtime = 0;
            try { mtime = File.GetLastWriteTimeUtc(filePath).Ticks; } catch { }
            string key = $"{filePath}|{mtime}|{includeDuration}";
            if (_metaCache.TryGetValue(key, out var cached))
                return cached;

            var meta = new LocalAudioMetadata { FilePath = filePath };
            string ext = Path.GetExtension(filePath).ToLowerInvariant();

            try
            {
                if (ext == ".mp3")
                    ReadMp3Id3v2(filePath, meta, extractCoverBytes: false, out _);
                else if (ext == ".flac")
                    ReadFlacMetadata(filePath, meta, extractCoverBytes: false, out _);
                else if (ext == ".m4a" || ext == ".mp4" || ext == ".aac")
                    ReadMp4Metadata(filePath, meta, extractCoverBytes: false, out _);
            }
            catch { }

            // Fallback dùng tên tệp nếu thẻ trống
            if (string.IsNullOrWhiteSpace(meta.Title))
            {
                string raw = Path.GetFileNameWithoutExtension(filePath);
                var parsed = DatabaseManager.ParseMetadata(raw);
                meta.Title = string.IsNullOrWhiteSpace(parsed.SongTitle) ? raw : parsed.SongTitle;
                if (string.IsNullOrWhiteSpace(meta.Artist) && parsed.Artist != "Unknown Artist")
                    meta.Artist = parsed.Artist;
            }

            if (includeDuration)
            {
                try
                {
                    using var reader = new AudioFileReader(filePath);
                    meta.Duration = reader.TotalTime;
                }
                catch
                {
                    try
                    {
                        using var mf = new MediaFoundationReader(filePath);
                        meta.Duration = mf.TotalTime;
                    }
                    catch { }
                }
            }

            if (_metaCache.Count > 1500) _metaCache.Clear();
            _metaCache[key] = meta;
            return meta;
        }

        public static byte[]? ExtractEmbeddedCoverBytes(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return null;

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            try
            {
                var dummy = new LocalAudioMetadata { FilePath = filePath };
                if (ext == ".mp3")
                {
                    ReadMp3Id3v2(filePath, dummy, extractCoverBytes: true, out var bytes);
                    return bytes;
                }
                if (ext == ".flac")
                {
                    ReadFlacMetadata(filePath, dummy, extractCoverBytes: true, out var bytes);
                    return bytes;
                }
                if (ext == ".m4a" || ext == ".mp4" || ext == ".aac")
                {
                    ReadMp4Metadata(filePath, dummy, extractCoverBytes: true, out var bytes);
                    return bytes;
                }
            }
            catch { }

            // Dự phòng: tìm ảnh cover.jpg / folder.jpg cùng thư mục
            try
            {
                string? dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    string[] candidates = { "cover.jpg", "cover.png", "folder.jpg", "folder.png", "front.jpg" };
                    foreach (var c in candidates)
                    {
                        string p = Path.Combine(dir, c);
                        if (File.Exists(p))
                        {
                            var fi = new FileInfo(p);
                            if (fi.Length > 0 && fi.Length <= 8 * 1024 * 1024)
                                return File.ReadAllBytes(p);
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        // =====================================================================
        // MP3 ID3v2.3 / ID3v2.4 PARSER (TIT2, TPE1, TALB, APIC)
        // =====================================================================
        private static void ReadMp3Id3v2(string path, LocalAudioMetadata meta, bool extractCoverBytes, out byte[]? coverBytes)
        {
            coverBytes = null;
            using var fs = File.OpenRead(path);
            byte[] header = new byte[10];
            if (fs.Read(header, 0, 10) < 10) return;
            if (header[0] != 'I' || header[1] != 'D' || header[2] != '3') return;

            byte version = header[3]; // 3 = v2.3, 4 = v2.4
            if (version < 3 || version > 4) return;

            int tagSize = ((header[6] & 0x7F) << 21) | ((header[7] & 0x7F) << 14) | ((header[8] & 0x7F) << 7) | (header[9] & 0x7F);
            int maxRead = Math.Min(tagSize, 10 * 1024 * 1024);
            long tagEnd = 10 + maxRead;

            byte[] frameHdr = new byte[10];
            while (fs.Position + 10 <= tagEnd)
            {
                if (fs.Read(frameHdr, 0, 10) < 10) break;
                if (frameHdr[0] == 0) break; // padding

                string frameId = Encoding.ASCII.GetString(frameHdr, 0, 4);
                int frameSize = version == 4
                    ? ((frameHdr[4] & 0x7F) << 21) | ((frameHdr[5] & 0x7F) << 14) | ((frameHdr[6] & 0x7F) << 7) | (frameHdr[7] & 0x7F)
                    : (frameHdr[4] << 24) | (frameHdr[5] << 16) | (frameHdr[6] << 8) | frameHdr[7];

                if (frameSize <= 0 || fs.Position + frameSize > tagEnd) break;

                if (frameId == "TIT2" || frameId == "TPE1" || frameId == "TALB")
                {
                    byte[] data = new byte[frameSize];
                    if (fs.Read(data, 0, frameSize) == frameSize)
                    {
                        string val = DecodeId3Text(data);
                        if (frameId == "TIT2" && string.IsNullOrWhiteSpace(meta.Title)) meta.Title = val;
                        else if (frameId == "TPE1" && string.IsNullOrWhiteSpace(meta.Artist)) meta.Artist = val;
                        else if (frameId == "TALB" && string.IsNullOrWhiteSpace(meta.Album)) meta.Album = val;
                    }
                }
                else if (frameId == "APIC")
                {
                    meta.HasEmbeddedCover = true;
                    if (extractCoverBytes && coverBytes == null && frameSize <= 6 * 1024 * 1024)
                    {
                        byte[] data = new byte[frameSize];
                        if (fs.Read(data, 0, frameSize) == frameSize)
                            coverBytes = ParseApicFrame(data);
                    }
                    else
                    {
                        fs.Seek(frameSize, SeekOrigin.Current);
                    }
                }
                else
                {
                    fs.Seek(frameSize, SeekOrigin.Current);
                }
            }
        }

        private static string DecodeId3Text(byte[] data)
        {
            if (data.Length <= 1) return "";
            byte enc = data[0];
            try
            {
                string s = enc switch
                {
                    0 => Encoding.Latin1.GetString(data, 1, data.Length - 1),
                    1 => DecodeUtf16WithBom(data, 1, data.Length - 1),
                    2 => Encoding.BigEndianUnicode.GetString(data, 1, data.Length - 1),
                    3 => Encoding.UTF8.GetString(data, 1, data.Length - 1),
                    _ => Encoding.UTF8.GetString(data, 1, data.Length - 1)
                };
                return s.Trim('\0', ' ', '\r', '\n');
            }
            catch { return ""; }
        }

        private static string DecodeUtf16WithBom(byte[] data, int offset, int count)
        {
            if (count >= 2 && data[offset] == 0xFE && data[offset + 1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(data, offset + 2, count - 2);
            if (count >= 2 && data[offset] == 0xFF && data[offset + 1] == 0xFE)
                return Encoding.Unicode.GetString(data, offset + 2, count - 2);
            return Encoding.Unicode.GetString(data, offset, count);
        }

        private static byte[]? ParseApicFrame(byte[] data)
        {
            if (data.Length < 10) return null;
            byte textEnc = data[0];
            int pos = 1;
            // Skip MIME type (null-terminated ASCII)
            while (pos < data.Length && data[pos] != 0) pos++;
            pos++; // skip null
            if (pos >= data.Length) return null;
            pos++; // skip picture type byte

            // Skip description (null-terminated in textEnc)
            if (textEnc == 1 || textEnc == 2)
            {
                while (pos + 1 < data.Length && !(data[pos] == 0 && data[pos + 1] == 0)) pos += 2;
                pos += 2;
            }
            else
            {
                while (pos < data.Length && data[pos] != 0) pos++;
                pos++;
            }

            if (pos >= data.Length) return null;
            int imgLen = data.Length - pos;
            if (imgLen < 32) return null;
            byte[] img = new byte[imgLen];
            Buffer.BlockCopy(data, pos, img, 0, imgLen);
            return img;
        }

        // =====================================================================
        // FLAC VORBIS COMMENT & PICTURE BLOCK PARSER
        // =====================================================================
        private static void ReadFlacMetadata(string path, LocalAudioMetadata meta, bool extractCoverBytes, out byte[]? coverBytes)
        {
            coverBytes = null;
            using var fs = File.OpenRead(path);
            byte[] magic = new byte[4];
            if (fs.Read(magic, 0, 4) < 4 || Encoding.ASCII.GetString(magic) != "fLaC") return;

            byte[] blkHdr = new byte[4];
            while (fs.Read(blkHdr, 0, 4) == 4)
            {
                bool isLast = (blkHdr[0] & 0x80) != 0;
                int blkType = blkHdr[0] & 0x7F;
                int blkLen = (blkHdr[1] << 16) | (blkHdr[2] << 8) | blkHdr[3];
                if (blkLen < 0 || fs.Position + blkLen > fs.Length) break;

                if (blkType == 4 && blkLen <= 512 * 1024) // VORBIS_COMMENT
                {
                    byte[] buf = new byte[blkLen];
                    if (fs.Read(buf, 0, blkLen) == blkLen)
                        ParseVorbisComment(buf, meta);
                }
                else if (blkType == 6) // PICTURE
                {
                    meta.HasEmbeddedCover = true;
                    if (extractCoverBytes && coverBytes == null && blkLen <= 8 * 1024 * 1024)
                    {
                        byte[] buf = new byte[blkLen];
                        if (fs.Read(buf, 0, blkLen) == blkLen)
                            coverBytes = ParseFlacPicture(buf);
                    }
                    else
                    {
                        fs.Seek(blkLen, SeekOrigin.Current);
                    }
                }
                else
                {
                    fs.Seek(blkLen, SeekOrigin.Current);
                }

                if (isLast) break;
            }
        }

        private static void ParseVorbisComment(byte[] buf, LocalAudioMetadata meta)
        {
            if (buf.Length < 8) return;
            int pos = 0;
            int vendorLen = BitConverter.ToInt32(buf, pos);
            pos += 4 + Math.Max(0, vendorLen);
            if (pos + 4 > buf.Length) return;

            int count = BitConverter.ToInt32(buf, pos);
            pos += 4;
            for (int i = 0; i < count && pos + 4 <= buf.Length; i++)
            {
                int len = BitConverter.ToInt32(buf, pos);
                pos += 4;
                if (len <= 0 || pos + len > buf.Length) break;
                string entry = Encoding.UTF8.GetString(buf, pos, len);
                pos += len;

                int eq = entry.IndexOf('=');
                if (eq <= 0) continue;
                string key = entry.Substring(0, eq).Trim().ToUpperInvariant();
                string val = entry.Substring(eq + 1).Trim();
                if (key == "TITLE" && string.IsNullOrWhiteSpace(meta.Title)) meta.Title = val;
                else if (key == "ARTIST" && string.IsNullOrWhiteSpace(meta.Artist)) meta.Artist = val;
                else if (key == "ALBUM" && string.IsNullOrWhiteSpace(meta.Album)) meta.Album = val;
            }
        }

        private static byte[]? ParseFlacPicture(byte[] buf)
        {
            int pos = 4; // picture type
            if (pos + 4 > buf.Length) return null;
            int mimeLen = ReadBigEndianInt32(buf, pos); pos += 4 + mimeLen;
            if (pos + 4 > buf.Length) return null;
            int descLen = ReadBigEndianInt32(buf, pos); pos += 4 + descLen;
            pos += 16; // width, height, depth, colors
            if (pos + 4 > buf.Length) return null;
            int imgLen = ReadBigEndianInt32(buf, pos); pos += 4;
            if (imgLen < 32 || pos + imgLen > buf.Length) return null;

            byte[] img = new byte[imgLen];
            Buffer.BlockCopy(buf, pos, img, 0, imgLen);
            return img;
        }

        // =====================================================================
        // MP4 / M4A ATOM PARSER (moov -> udta -> meta -> ilst -> ©nam, ©ART, covr)
        // =====================================================================
        private static void ReadMp4Metadata(string path, LocalAudioMetadata meta, bool extractCoverBytes, out byte[]? coverBytes)
        {
            coverBytes = null;
            using var fs = File.OpenRead(path);
            ScanMp4Atoms(fs, 0, fs.Length, meta, extractCoverBytes, ref coverBytes, depth: 0);
        }

        private static void ScanMp4Atoms(Stream s, long start, long end, LocalAudioMetadata meta, bool extractCover, ref byte[]? coverBytes, int depth)
        {
            if (depth > 6) return;
            s.Position = start;
            byte[] hdr = new byte[8];

            while (s.Position + 8 <= end)
            {
                long atomStart = s.Position;
                if (s.Read(hdr, 0, 8) < 8) break;
                long size = ReadBigEndianUInt32(hdr, 0);
                string type = Encoding.Latin1.GetString(hdr, 4, 4);

                long headerLen = 8;
                if (size == 1 && s.Position + 8 <= end)
                {
                    byte[] ext = new byte[8];
                    if (s.Read(ext, 0, 8) < 8) break;
                    size = (long)ReadBigEndianUInt64(ext, 0);
                    headerLen = 16;
                }
                else if (size == 0)
                {
                    size = end - atomStart;
                }

                if (size < headerLen || atomStart + size > end) break;
                long payloadStart = atomStart + headerLen;
                long atomEnd = atomStart + size;

                if (type == "moov" || type == "udta" || type == "ilst")
                {
                    ScanMp4Atoms(s, payloadStart, atomEnd, meta, extractCover, ref coverBytes, depth + 1);
                }
                else if (type == "meta")
                {
                    // 'meta' is a full-box (4 bytes version/flags before child atoms)
                    if (payloadStart + 4 < atomEnd)
                        ScanMp4Atoms(s, payloadStart + 4, atomEnd, meta, extractCover, ref coverBytes, depth + 1);
                }
                else if (type == "\u00a9nam" || type == "\u00a9ART" || type == "\u00a9alb" || type == "covr")
                {
                    byte[]? dataBytes = ReadMp4DataSubAtom(s, payloadStart, atomEnd);
                    if (dataBytes != null && dataBytes.Length > 0)
                    {
                        if (type == "covr")
                        {
                            meta.HasEmbeddedCover = true;
                            if (extractCover && coverBytes == null) coverBytes = dataBytes;
                        }
                        else
                        {
                            string text = Encoding.UTF8.GetString(dataBytes).Trim('\0', ' ');
                            if (type == "\u00a9nam" && string.IsNullOrWhiteSpace(meta.Title)) meta.Title = text;
                            else if (type == "\u00a9ART" && string.IsNullOrWhiteSpace(meta.Artist)) meta.Artist = text;
                            else if (type == "\u00a9alb" && string.IsNullOrWhiteSpace(meta.Album)) meta.Album = text;
                        }
                    }
                }

                s.Position = atomEnd;
            }
        }

        private static byte[]? ReadMp4DataSubAtom(Stream s, long start, long end)
        {
            s.Position = start;
            byte[] hdr = new byte[8];
            while (s.Position + 8 <= end)
            {
                long aStart = s.Position;
                if (s.Read(hdr, 0, 8) < 8) break;
                long sz = ReadBigEndianUInt32(hdr, 0);
                string tp = Encoding.Latin1.GetString(hdr, 4, 4);
                if (sz < 16 || aStart + sz > end) break;
                if (tp == "data")
                {
                    // Skip 8 bytes (type indicator + locale)
                    s.Position = aStart + 16;
                    int payloadLen = (int)(sz - 16);
                    if (payloadLen <= 0 || payloadLen > 6 * 1024 * 1024) return null;
                    byte[] buf = new byte[payloadLen];
                    int r = s.Read(buf, 0, payloadLen);
                    return r == payloadLen ? buf : null;
                }
                s.Position = aStart + sz;
            }
            return null;
        }

        private static int ReadBigEndianInt32(byte[] b, int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
        private static uint ReadBigEndianUInt32(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        private static ulong ReadBigEndianUInt64(byte[] b, int o) => ((ulong)ReadBigEndianUInt32(b, o) << 32) | ReadBigEndianUInt32(b, o + 4);
    }
}
