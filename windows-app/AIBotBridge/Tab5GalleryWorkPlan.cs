using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal sealed partial class Tab5Gallery
{
    private sealed record WorkPlanEntry(int Origin, string Hashes);
    private sealed record WorkComparison(string Revision, string Summary, WorkPlanEntry[] Entries);
    private readonly Dictionary<string, WorkComparison> _workPlans = [];

    // Each physical date contributes two optional complete-work fingerprints.
    // Compare the entire edition before serializing even the first batch.
    private static WorkPlanEntry[] CompareWorks(Artwork[] works, GalleryPackManifest pack, byte[] saved)
    {
        var positions = new Dictionary<string,int>(StringComparer.Ordinal);
        for (int i = 0; i < saved.Length; i += 32)
        {
            var hash = saved.AsSpan(i, 32);
            if (hash.IndexOfAnyExcept((byte)0) >= 0) positions.TryAdd(Convert.ToHexString(hash), i / 64);
        }
        var result = new WorkPlanEntry[works.Length];
        for (int i = 0; i < works.Length; i++)
        {
            var w = works[i];
            if (w.Frames.Length is < 1 or > 64 || w.PortraitFrames?.Length != w.Frames.Length)
                throw new InvalidDataException();
            using var input = new MemoryStream();
            input.Write(Encoding.UTF8.GetBytes(w.WorkId ?? w.Source));
            input.WriteByte(0);
            int start = (int)input.Length;
            for (int page = 0; page < w.Frames.Length; page++)
            {
                foreach (string file in new[]{w.Frames[page], w.PortraitFrames[page]})
                {
                    if (!pack.Files.TryGetValue(file, out var h) || h.Length != 64) throw new InvalidDataException();
                    input.Write(Convert.FromHexString(h));
                }
            }
            var bytes = input.GetBuffer().AsSpan(0, (int)input.Length);
            string digest = Convert.ToHexString(SHA256.HashData(bytes));
            result[i] = new(positions.GetValueOrDefault(digest, -1), Convert.ToHexString(bytes[start..]).ToLowerInvariant());
        }
        return result;
    }

    // A TF fingerprint hit can still fail integrity checks or origin reservation.
    // Keep the complete fallback manifest available without reading JPEG data.
    internal static int[]? WorkSizes(string directory, string[] landscape, string[] portrait)
    {
        if (landscape.Length is < 1 or > 64 || landscape.Length != portrait.Length) return null;
        try
        {
            var dir = new DirectoryInfo(directory);
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0 ||
                dir.Parent is not { Exists: true } root || (root.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var sizes = new int[landscape.Length * 2];
            for (int j = 0; j < sizes.Length; j++)
            {
                string file = (j % 2 == 0 ? landscape : portrait)[j / 2];
                if (string.IsNullOrEmpty(file) || Path.GetFileName(file) != file ||
                    !file.EndsWith(".jpg", StringComparison.Ordinal) || file.Contains(':')) return null;
                var info = new FileInfo(Path.Combine(directory, file));
                if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Directory)) != 0 ||
                    info.Length is < 16 or > 1048576) return null;
                sizes[j] = (int)info.Length;
            }
            return sizes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private (int Status, object Body) WorkPlan(string category, string directory, string revision, string from,
        Artwork[] works, GalleryPackManifest pack, byte[] saved, int start)
    {
        if ((uint)start >= works.Length) return (400, new { error = "invalid_gallery_range" });
        if (!_workPlans.TryGetValue(category, out var plan) || plan.Revision != revision || plan.Summary != from)
            _workPlans[category] = plan = new(revision, from, CompareWorks(works, pack, saved));

        using var data = new MemoryStream();
        int end = start;
        for (; end < Math.Min(start + 32, works.Length); end++)
        {
            var item = plan.Entries[end];
            var work = works[end];
            var guide = Guide(directory, work, 0);
            var projected = Tab5ArtGuides.ForReader(guide, 3);
            byte[] line = "{}"u8.ToArray();
            if (projected != null && projected.WorkId == (work.WorkId ?? work.Source))
            {
                var node = JsonSerializer.SerializeToNode(projected, Tab5ArtGuides.WireOptions)!.AsObject();
                if (projected.TranscriptionPages > 1)
                    node["transcriptionPageTexts"] = JsonSerializer.SerializeToNode(Tab5ArtGuides.TextPages(guide!.Transcription), Tab5ArtGuides.WireOptions);
                int[]? sizes = WorkSizes(directory, work.Frames, work.PortraitFrames!);
                if (sizes is null && item.Origin < 0) throw new InvalidDataException();
                line = JsonSerializer.SerializeToUtf8Bytes(new { index = end, origin = item.Origin, hashes = item.Hashes, sizes, guide = node }, Tab5ArtGuides.WireOptions);
            }
            if (line.Length > 96 * 1024) line = "{}"u8.ToArray();
            if (data.Length + line.Length + 1 > 256 * 1024) break;
            data.Write(line);
            data.WriteByte(10);
        }
        byte[] bytes = data.ToArray();
        string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        _guideBatches[category] = new(from, sha, bytes, bytes.Length, end - start);
        return (200, new { revision, from, start, end, sha, bytes = bytes.Length, works = works.Length,
            matched = plan.Entries.Count(e => e.Origin >= 0) });
    }
}
