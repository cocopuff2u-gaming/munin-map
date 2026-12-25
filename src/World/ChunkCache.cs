using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace MuninMap.World
{
    // What the sweep published, kept on disk so a restarted server serves it at once instead of
    // after its first sweep: one line per chunk, "key rev count hash<TAB>json". Written on a background
    // thread when something changed. hash is the chunk's fingerprint in the sweep (what it was built
    // from): trusted only from a file this same Munin Map and game version wrote (the second line), so
    // the first sweep after a restart skips the chunks that didn't change; after an update every chunk
    // is built again once, in case its format changed.
    internal static class ChunkCache
    {
        public struct Line { public int key, rev, count, hash; public bool hasHash; public string json; }

        // what wrote a cache file: chunk JSON and fingerprints only mean the same thing under the same code and game
        public static string Stamp
        {
            get
            {
                string game = "?";
                try { game = global::Version.CurrentVersion.ToString(); } catch { }
                return "munin " + MuninMap.VERSION + " game " + game;
            }
        }

        public static void Save(string path, List<Line> lines) => Save(path, () => lines);

        // lines: listed on the writing thread, off the game's (a big world's listing took a good part
        // of a frame); the chunk tables are concurrent dictionaries whose chunks are replaced, never changed
        public static void Save(string path, Func<List<Line>> listLines)
        {
            if (path == null) return;
            string stamp = Stamp;   // (on the game's thread)
            new Thread(() =>
            {
                try
                {
                    var lines = listLines();
                    var sb = new StringBuilder(lines.Count * 256);
                    sb.Append("grid ").Append(Tiles.TileMath.WORLD_SIZE).Append('\n');   // chunk keys only mean something on this grid
                    sb.Append(stamp).Append('\n');   // (no tab: older versions skip it)
                    foreach (var l in lines)
                    {
                        sb.Append(l.key).Append(' ').Append(l.rev).Append(' ').Append(l.count);
                        if (l.hasHash) sb.Append(' ').Append(l.hash);
                        sb.Append('\t').Append(l.json).Append('\n');
                    }
                    File.WriteAllText(path + ".tmp", sb.ToString());
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(path + ".tmp", path);
                }
                catch (Exception e) { ZLog.LogWarning("MuninMap: cache " + Path.GetFileName(path) + ": " + e.Message); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }

        public static List<Line> Load(string path)
        {
            var list = new List<Line>();
            string stamp = Stamp;
            try
            {
                if (path == null || !File.Exists(path)) return list;
                var all = File.ReadAllLines(path);
                if (all.Length == 0 || all[0] != "grid " + Tiles.TileMath.WORLD_SIZE) return list;   // another grid (or older): rebuilt by the first sweep
                bool trusted = all.Length > 1 && all[1] == stamp;   // fingerprints from another version: built again once
                foreach (string s in all)
                {
                    int tab = s.IndexOf('\t');
                    if (tab < 0) continue;
                    var h = s.Substring(0, tab).Split(' ');
                    if (h.Length < 3 || h.Length > 4 || !int.TryParse(h[0], out int key) || !int.TryParse(h[1], out int rev) || !int.TryParse(h[2], out int count)) continue;
                    int hash = 0;
                    bool hasHash = trusted && h.Length == 4 && int.TryParse(h[3], out hash);
                    list.Add(new Line { key = key, rev = rev, count = count, hash = hash, hasHash = hasHash, json = s.Substring(tab + 1) });
                }
            }
            catch (Exception e) { ZLog.LogWarning("MuninMap: cache " + Path.GetFileName(path) + ": " + e.Message); list.Clear(); }
            return list;
        }
    }
}
