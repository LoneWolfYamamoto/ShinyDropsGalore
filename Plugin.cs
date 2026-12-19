#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Entities;

// Shiny Drops Galore (ShinyDropsGalore) 1.0.0
// SharpPluginLoader 2.0.0 plugin for Monster Hunter: World Iceborne, PC, game version 15.23 (build 421810).
//
// When a large monster loses health (from anyone's attack), it drops many glowing drops at once. Mode (1 - 3):
//   1: on the first hit, 10 times the monster's normal limit of glowing drops.
//   2: on every hit, drops up to the normal limit again; the limit never runs out.
//   3: on the first hit, 60 drops in all, shared out like the monster's normal limits.
// The drops are made with the game's own drop function (the same call the game makes for its own glowing drops), so
// the game draws what each drop gives as usual and scatters them on the ground around the monster. The only value the
// plugin writes is the drop limit of each kind in the monster's drop data. It works only on the game thread
// (OnUpdate), at most 8 drops a frame, and waits while 150 or more drops are on the ground.
// InMultiplayer (on by default): when off, nothing is done while another hunter is in the stage or more than one
// member is in the quest session (an unreadable session counts as multiplayer). Other hunters may see the pile and
// pick from it.
// Safety: it runs only when the exe is build 421810 and six byte patterns of the functions it uses are where they
// are expected (a 5-byte jump of another mod at a function start is accepted); else it stays off and says why in the
// SharpPluginLoader log.
// Settings: nativePC\plugins\CSharp\ShinyDropsGalore\ShinyDropsGalore.json (made on the first start). The own log
// (WriteLog, off by default) goes to nativePC\plugins\CSharp\ShinyDropsGalore\logs\.

namespace ShinyDropsGalore;

public sealed class Config
{
    // Off = the plugin does nothing.
    public bool Enabled { get; set; } = true;
    // 1 = first hit, 10 times the limit; 2 = every hit, up to the limit (never runs out); 3 = first hit, 60 drops.
    // A monster keeps the mode it got on its first hit.
    public int Mode { get; set; } = 1;
    // Also in multiplayer. Off = nothing is done while another hunter is in the stage or more than one member is in
    // the quest session.
    public bool InMultiplayer { get; set; } = true;
    // Write the plugin's own log file (nativePC\plugins\CSharp\ShinyDropsGalore\logs\).
    public bool WriteLog { get; set; } = false;
}

public unsafe class Plugin : IPlugin
{
    public string Name => "Shiny Drops Galore";
    public string Author => "LoneWolfYamamoto";

    private const string Version = "1.0.0";
    private const uint Build421810 = 0x66D13CB6;

    // ---- places (game version 15.23, build 421810) ----
    private const int MgrOff = 0x1D0D8;
    private const int OwnerOff = 0x08, CapOff = 0x18, CntOff = 0x44, RowOff = 0x7C;
    private const int Kinds = 11;
    private const int EmPos = 0x240;
    private const int EmTune = 0x89E0, TuneDropPop = 0xF8, TuneHgt = 0xF0, DropPopCaps = 0xB8;
    private const int HgtBase = 0xB8, HgtStride = 0xC8, HgtRows = 0xC;
    private const int EmType = 0x12280, EmAi = 0x12278, AiMrFlag = 0x8E6;
    private const int EmHealthComp = 0x7670, HcMax = 0x60, HcCur = 0x64;
    private const long RvaQuestFlags = 0x500ED30;
    private const long RvaSpawn = 0x2CB220;
    private const long RvaPlayerMgr = 0x500ECA0, RvaNet = 0x51C46B8;
    private const double MultiEvery = 0.5;

    private const int PerFrame = 8;           // drop calls per frame at most (each call searches the ground)
    private const int GroundLimit = 150;      // with this many drops on the ground, wait for pickups (nothing is lost)
    private const double RetryEvery = 5.0;    // seconds before a monster with no droppable kind is tried again
    private const int Mode3Total = 60;
    private const int Mode1Mult = 10;
    private const double TopUpEvery = 0.25;   // Mode 2: seconds between two top-ups

    private static byte[] H(string s) => s.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray();
    private static readonly (string name, long rva, byte[] bytes, bool callTarget)[] Anchors =
    {
        ("spawn entry (called by this mod)", RvaSpawn, H("4C 89 4C 24 20 55 56 41 54 41 56 48 8D AC 24 D8 FD FF FF 48 81 EC 28 03 00 00 41 8B F0 44 8B E2"), true),
        ("spawn: cap +0x18 vs count +0x44", 0x2CB3C7, H("48 63 C6 41 8B 4C 86 18 85 C9 0F 84 3C 04 00 00 41 39 4C 86 44 0F 83 31 04 00 00"), false),
        ("situation drop: position em+0x240..0x248", 0x2CCDFE, H("F3 0F 10 B0 40 02 00 00 F3 0F 10 B8 44 02 00 00 F3 44 0F 10 80 48 02 00 00"), false),
        ("receiver: drop manager at em+0x1D0D8", 0x1CC8B31, H("44 8B 46 14 48 8D 8F D8 D0 01 00 0F B6 56 10"), false),
        ("getter: rEmDropPop = [[em+0x89E0]+0xF8]", 0x1CB7080, H("48 8B 81 E0 89 00 00 48 8B 80 F8 00 00 00 C3"), false),
        ("getter: item rows [[em+0x89E0]+0xF0]+0xB8+idx*0xC8", 0x1CB7257, H("8B 90 80 00 00 00 48 8B 81 E0 89 00 00 4C 69 C2 C8 00 00 00 48 8B 80 F0 00 00 00 48 05 B8 00 00 00"), false),
    };

    // ---- safe reads and writes ----
    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
    private static readonly IntPtr Self = new(-1);

    private static bool TryRead<T>(long address, out T value) where T : unmanaged
    {
        value = default;
        if (address < 0x10000 || address >= 0x7FFF_FFFF_0000) return false;
        T v;
        if (!ReadProcessMemory(Self, new IntPtr(address), &v, sizeof(T), out var n) || n != sizeof(T)) return false;
        value = v;
        return true;
    }

    private static bool TryWriteInt(long address, int value)
    {
        if (address < 0x10000 || address >= 0x7FFF_FFFF_0000) return false;
        return WriteProcessMemory(Self, new IntPtr(address), &value, 4, out var n) && n == 4;
    }

    private static bool TryReadBytes(long address, byte[] buf, int len)
    {
        if (address < 0x10000 || address >= 0x7FFF_FFFF_0000 || len <= 0 || len > buf.Length) return false;
        fixed (byte* p = buf) return ReadProcessMemory(Self, new IntPtr(address), p, len, out var n) && n == len;
    }

    private static bool Plausible(long p) => p >= 0x10000 && p < 0x7FFF_FFFF_0000 && (p & 7) == 0;
    private static long Ptr(long a) => TryRead(a, out long v) && Plausible(v) ? v : 0;

    private static bool ReadInts(long a, int[] r)
    {
        for (int k = 0; k < r.Length; k++) if (!TryRead(a + 4 * k, out r[k])) return false;
        return true;
    }

    // ---- log ----
    private const int MaxLines = 20000;
    private readonly object _lock = new();
    private StreamWriter? _w;
    private int _lines;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double Now => _clock.Elapsed.TotalSeconds;
    private string _dir = "";

    private void OpenLog()
    {
        try
        {
            var logs = Path.Combine(_dir, "logs");
            Directory.CreateDirectory(logs);
            var fs = new FileStream(Path.Combine(logs, $"ShinyDropsGalore_{DateTime.Now:yyyy-MM-dd_HHmmss}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception e) { _w = null; Log.Warn($"[ShinyDropsGalore] could not open its log: {e.Message}"); }
    }

    private static string PluginDir()
    {
        string? exe = null;
        try { exe = Process.GetCurrentProcess().MainModule?.FileName; } catch { }
        var root = exe != null ? Path.GetDirectoryName(exe)! : Environment.CurrentDirectory;
        return Path.Combine(root, "nativePC", "plugins", "CSharp", "ShinyDropsGalore");
    }

    // Lines for the SharpPluginLoader log as well (the reasons the plugin stays off)
    private void Warn(string s) { Write(s); Log.Warn("[ShinyDropsGalore] " + s); }

    // important lines (summaries) may go ReserveLines past the line limit
    private const int ReserveLines = 1000;
    private void Write(string s, bool important = false)
    {
        lock (_lock)
        {
            if (_w == null || _lines >= MaxLines + (important ? ReserveLines : 0)) return;
            _lines++;
            try
            {
                _w.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s}");
                if (_lines == MaxLines) _w.WriteLine("line limit reached; no more lines this session");
            }
            catch { }
        }
    }

    // ---- settings ----
    private Config _config = new();

    // the file is edited by hand: names in any case, comments and trailing commas are accepted
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };

    private void LoadConfig()
    {
        var path = Path.Combine(_dir, "ShinyDropsGalore.json");
        bool readOk = true;
        try
        {
            Directory.CreateDirectory(_dir);
            if (File.Exists(path)) _config = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), ReadOptions) ?? new Config();
        }
        catch (Exception e) { _config = new Config(); readOk = false; Log.Warn($"[ShinyDropsGalore] ShinyDropsGalore.json could not be read ({e.Message}); the defaults are used and the file is left as it is"); }
        _config.Mode = ModeOf(_config);
        // write the file back (adds settings missing from it), unless it could not be read
        if (readOk)
            try { File.WriteAllText(path, JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) { Log.Warn($"[ShinyDropsGalore] could not write ShinyDropsGalore.json: {e.Message}"); }
    }

    private static int ModeOf(Config c) => Math.Clamp(c.Mode, 1, 3);

    // ---- state ----
    private bool _ready;   // true once all startup checks passed
    private long _exe;
    private delegate* unmanaged<nint, int, uint, float*, long, int, void> _spawn;

    private sealed class Mon
    {
        public long Em;
        public string Label = "";
        public bool Valid, Skip, Reported;
        public int[] InitCaps = new int[Plugin.Kinds];
        public float FirstHp = -1, LastHp = -1;
        public bool Applied;
        public int AppliedMode;
        public double LastTry = -100;        // when no kind could be dropped: the next time to try
        public readonly List<(int call, int eff)> Kinds = new();
        public double LastTopUp = -10;
        public int Spawned, Refused, TopUps, Restores, RestoredAmount;
        public int[] SpawnedByKind = new int[Plugin.Kinds];
        public bool Summarized, BurstDone;
        public double FirstSeen, MissingSince = -1;
    }

    private sealed class Job { public Mon M = null!; public int Call, Eff, Left, Refusals; public double WaitUntil; }
    private const int MaxRefusals = 3;        // refused this many times in a row: the rest of that kind is given up
    private const double MissingForget = 2.0; // seconds out of the loader's monster list before a monster is forgotten

    // _mons and _jobs are used only inside OnUpdate (the game thread). Other loader events only queue work for the next
    // OnUpdate, so nothing changes them while the game's drop function runs.
    private readonly Dictionary<long, Mon> _mons = new();
    private readonly List<Job> _jobs = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<long> _destroyed = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _questLeft = new();
    private HashSet<long> _live = new();
    private int _lastMode = -1;
    private bool _lastEnabled = true, _paused;
    private string? _multiWhy, _lastMultiWhy;
    private bool _lastInMulti = true;
    private double _multiAt = -1;

    // ---- start ----
    public void OnLoad()
    {
        try
        {
            _dir = PluginDir();
            LoadConfig();
            if (_config.WriteLog) OpenLog();
            Write($"ShinyDropsGalore {Version} loaded");
            Write($"config: Enabled {_config.Enabled} Mode {_config.Mode} InMultiplayer {_config.InMultiplayer}");
            try { var m = Process.GetCurrentProcess().MainModule; if (m != null) _exe = m.BaseAddress.ToInt64(); } catch { _exe = 0; }
            uint stamp = 0;
            if (_exe != 0 && TryRead(_exe + 0x3C, out int lfanew) && lfanew > 0 && lfanew < 0x1000 && TryRead(_exe + lfanew + 8, out uint ts)) stamp = ts;
            if (stamp != Build421810) { Warn($"the game exe (timestamp 0x{stamp:X8}) is not version 15.23 (build 421810): the plugin stays off"); return; }
            foreach (var (name, rva, bytes, callTarget) in Anchors)
            {
                var got = new byte[bytes.Length];
                if (!TryReadBytes(_exe + rva, got, got.Length)) { Warn($"pattern '{name}' at exe+0x{rva:X} could not be read: the plugin stays off"); return; }
                if (got.AsSpan().SequenceEqual(bytes)) { Write($"pattern ok: {name}"); continue; }
                bool jmpHook = bytes.Length > 6 && got[0] == 0xE9 && got.AsSpan(5).SequenceEqual(bytes.AsSpan(5));
                if (jmpHook) { Write($"pattern ok with a jmp at its start (another mod hooks it{(callTarget ? "; calls go through that hook" : "")}): {name}"); continue; }
                Warn($"pattern '{name}' at exe+0x{rva:X} is {BitConverter.ToString(got)}, not as expected (another mod or another game version): the plugin stays off");
                return;
            }
            _spawn = (delegate* unmanaged<nint, int, uint, float*, long, int, void>)(_exe + RvaSpawn);
            _ready = true;
            Write("all patterns ok: plugin on");
            Log.Info($"[ShinyDropsGalore] {Version} on: Enabled {_config.Enabled}, Mode {_config.Mode}, InMultiplayer {_config.InMultiplayer}");
        }
        catch (Exception e) { _ready = false; Log.Error($"[ShinyDropsGalore] start failed, the plugin stays off: {e.GetType().Name}: {e.Message}"); }
    }

    public void OnUnload()
    {
        try { lock (_lock) { _w?.Dispose(); _w = null; } } catch { }
        _w = null;
    }

    public void OnQuestEnter(int questId) { try { Write($"QUEST_ENTER id {questId}"); } catch { } }
    public void OnQuestLeave(int questId) { try { _questLeft.Enqueue("quest leave"); Write($"QUEST_LEAVE id {questId}"); } catch { } }
    public void OnMonsterDestroy(Monster monster) { try { _destroyed.Enqueue(monster.Instance); } catch { } }

    private void Forget(long em, string why)
    {
        if (!_mons.TryGetValue(em, out var m)) return;
        Summary(m, why);
        _jobs.RemoveAll(j => j.M == m);
        _mons.Remove(em);
    }

    // ---- every frame ----
    public void OnUpdate(float deltaTime)
    {
        if (!_ready) return;
        try { Tick(); }
        catch (Exception e) { Write($"error in OnUpdate (skipped this frame): {e.GetType().Name}: {e.Message}"); }
    }

    private void Tick()
    {
        // after leaving a quest: drop the pending drops and leave the current monsters alone (no game calls during clean-up)
        while (_questLeft.TryDequeue(out var why))
        {
            if (_jobs.Count > 0) Write($"quest left: {_jobs.Sum(j => j.Left)} pending drops dropped");
            _jobs.Clear();
            foreach (var m in _mons.Values.ToArray()) { Summary(m, why); m.Skip = true; }
        }
        while (_destroyed.TryDequeue(out var gone)) Forget(gone, "destroy");

        int mode = ModeOf(_config);
        bool enabled = _config.Enabled, inMulti = _config.InMultiplayer;
        if (mode != _lastMode || enabled != _lastEnabled || inMulti != _lastInMulti)
        {
            Write($"setting: Enabled {enabled} Mode {mode} InMultiplayer {inMulti} multiplayer now: {_multiWhy ?? "no"}{(!inMulti && _multiWhy != null ? " (held)" : "")} (a mode applies to monsters not hit yet; pending drops wait while off)");
            _lastMode = mode; _lastEnabled = enabled; _lastInMulti = inMulti;
        }
        // with InMultiplayer off, check every frame (stop at once in multiplayer); with it on, every 0.5 s (for the log only)
        if (!inMulti || _multiAt < 0 || Now - _multiAt >= MultiEvery) { _multiAt = Now; _multiWhy = MultiWhy(); }
        if (_multiWhy != _lastMultiWhy)
        {
            Write(_multiWhy != null ? $"multiplayer: {_multiWhy}{(inMulti ? "" : " (InMultiplayer off: nothing is dropped, pending drops wait)")}" : "multiplayer: no (alone)");
            _lastMultiWhy = _multiWhy;
        }
        // multiplayer with InMultiplayer off acts as Enabled off (no new drops, no limit restores, pending drops wait)
        enabled = enabled && (_multiWhy == null || inMulti);

        Monster[] all;
        try { all = Monster.GetAllMonsters(); } catch { return; }
        var live = new HashSet<long>();
        foreach (var mon in all)
        {
            long em = mon.Instance;
            live.Add(em);
            _mons.TryAdd(em, new Mon { Em = em, FirstSeen = Now });
        }
        _live = live;
        foreach (var m in _mons.Values.ToArray())
        {
            if (live.Contains(m.Em)) { m.MissingSince = -1; continue; }
            if (m.MissingSince < 0) m.MissingSince = Now;
            else if (Now - m.MissingSince >= MissingForget) Forget(m.Em, "left the monster list");
        }

        foreach (var m in _mons.Values.ToArray()) Step(m, enabled, mode);
        if (enabled) Pump();
    }

    // Why this is multiplayer, else null: another hunter in the stage, or more than one member in the quest session
    // (an unreadable session counts as multiplayer).
    private string? MultiWhy()
    {
        long pl = 0;
        try { pl = Player.MainPlayer?.Instance ?? 0; } catch { pl = 0; }
        long sp = Ptr(_exe + RvaPlayerMgr);
        // the own hunter not readable yet (loading into an SOS quest, for example): counts as multiplayer (only waits)
        if (pl == 0) return "own hunter not readable yet";
        if (sp != 0)
            for (int i = 0; i < 24; i++)
            {
                long p = Ptr(sp + 0x58 + i * 0x740L);
                if (p != 0 && p != pl && TryRead(p + 0xC, out byte f) && (f & 0xE) != 0) return "another hunter in the stage";
            }
        long net = Ptr(_exe + RvaNet);
        long s0 = net != 0 ? Ptr(net + 0x258) : 0;
        long db0 = s0 != 0 ? Ptr(s0 + 0x10) : 0;
        if (db0 != 0 && TryRead(db0 + 0xBFF0, out byte on) && (on & 1) != 0)
        {
            var flags = new byte[16 * 0x130];
            if (!TryReadBytes(db0 + 0x66D0, flags, flags.Length)) return "quest session unreadable";
            int members = 0;
            for (int i = 0; i < 16; i++) if (flags[i * 0x130] != 0) members++;
            if (members > 1) return $"{members} members in the quest session";
        }
        return null;
    }

    private static bool ReadHp(long em, out float cur, out float max)
    {
        cur = max = 0;
        long hc = Ptr(em + EmHealthComp);
        return hc != 0 && TryRead(hc + HcMax, out max) && TryRead(hc + HcCur, out cur) && max > 0;
    }

    private bool Alive(long em) => _live.Contains(em) && TryRead(em + MgrOff + OwnerOff, out long owner) && owner == em;

    private int[]? SourceCaps(long em)
    {
        long tune = Ptr(em + EmTune);
        long dropPop = tune != 0 ? Ptr(tune + TuneDropPop) : 0;
        var r = new int[Kinds];
        return dropPop != 0 && ReadInts(dropPop + DropPopCaps, r) ? r : null;
    }

    // the reward table row of kind k (the monster's own override if 0 or more, else the quest-rank table); negative = none
    private int RowOf(long em, int k)
    {
        if (TryRead(em + MgrOff + RowOff + 4 * k, out int ov) && ov >= 0) return ov;
        long tune = Ptr(em + EmTune);
        long hgt = tune != 0 ? Ptr(tune + TuneHgt) : 0;
        long qf = Ptr(_exe + RvaQuestFlags);
        if (hgt == 0 || qf == 0 || !TryRead(qf + 0x80, out uint idx) || idx >= 64) return -1;
        return TryRead(hgt + HgtBase + (long)idx * HgtStride + HgtRows + 4 * k, out int row) ? row : -1;
    }

    // the game reads kinds 5-7 as 8-10 for a monster with the flag at AiData+0x8E6 (Guiding Lands) and uses those limits
    private static int PredictEff(long em, int k)
    {
        if (k < 5 || k > 7) return k;
        long ai = Ptr(em + EmAi);
        return ai != 0 && TryRead(ai + AiMrFlag, out byte f) && f != 0 ? k + 3 : k;
    }

    private void Step(Mon m, bool enabled, int mode)
    {
        long em = m.Em, mgr = em + MgrOff;
        if (m.Skip) return;
        if (!m.Valid)
        {
            if (!_live.Contains(em)) return;
            if (!Alive(em))
            {
                if (!m.Reported && Now - m.FirstSeen > 10) { m.Reported = true; Write($"em 0x{em:X}: drop manager is not this monster's (small monster or not ready); left alone"); }
                return;
            }
            var src = SourceCaps(em);
            var caps = new int[Kinds];
            if (src == null || src.Sum() <= 0 || !ReadInts(mgr + CapOff, caps)) return;
            if (caps.Sum() <= 0 && Now - m.FirstSeen < 10) return;   // limits not copied yet (after 10 s: taken as used up)
            TryRead(em + EmType, out int type);
            m.Label = $"em{type}@{(em & 0xFFFFFF):X6}";
            Array.Copy(src, m.InitCaps, Kinds);
            m.Valid = true;
            var rows = Enumerable.Range(0, Kinds).Select(k => RowOf(em, k)).ToArray();
            if (src.All(v => v <= 1))
            {
                m.Skip = true;
                Write($"MONSTER {m.Label}: data caps all 1 or less [{string.Join(",", src)}] (small monster): left alone");
                return;
            }
            Write($"MONSTER {m.Label}: data caps [{string.Join(",", src)}] now [{string.Join(",", caps)}] rows [{string.Join(",", rows)}] " +
                  $"hp {(ReadHp(em, out var h0, out var hm0) ? $"{h0:0}/{hm0:0}" : "?")}");
            return;
        }
        if (!_live.Contains(em)) return;   // wait while it is out of the list for a moment
        if (!Alive(em)) { Summary(m, "manager owner changed"); m.Skip = true; _jobs.RemoveAll(j => j.M == m); return; }

        if (!ReadHp(em, out float hp, out _)) return;
        if (m.FirstHp < 0) { m.FirstHp = hp; m.LastHp = hp; return; }
        bool hit = hp < m.LastHp - 0.01f;
        m.LastHp = hp;

        // Mode 2: keep each limit at least at the monster's data value (pickups never use it up)
        if (m.Applied && m.AppliedMode == 2 && enabled)
            foreach (var (_, eff) in m.Kinds)
                if (TryRead(mgr + CapOff + 4 * eff, out int c) && c < m.InitCaps[eff] && TryWriteInt(mgr + CapOff + 4 * eff, m.InitCaps[eff]))
                { m.Restores++; m.RestoredAmount += m.InitCaps[eff] - c; }

        if (!hit || !enabled) return;
        if (!m.Applied)
        {
            if (Now - m.LastTry >= RetryEvery && GroundTotal() < GroundLimit) Apply(m, mode);
            return;
        }
        if (m.AppliedMode == 2 && Now - m.LastTopUp >= TopUpEvery)
        {
            m.LastTopUp = Now;
            bool any = false;
            foreach (var (call, eff) in m.Kinds) any |= Queue(m, call, eff);
            if (any) m.TopUps++;
        }
    }

    // drops one of kind call and returns the kind whose ground count grew, else -1
    private int SpawnOne(Mon m, int call)
    {
        long em = m.Em, mgr = em + MgrOff;
        var before = new int[Kinds];
        var after = new int[Kinds];
        if (!ReadInts(mgr + CntOff, before)) return -1;
        if (!TryRead(em + EmPos, out float x) || !TryRead(em + EmPos + 4, out float y) || !TryRead(em + EmPos + 8, out float z)) return -1;
        float* pos = stackalloc float[4];
        pos[0] = x; pos[1] = y; pos[2] = z; pos[3] = 0f;
        _spawn((nint)mgr, 0, (uint)call, pos, 10, -1);
        if (!ReadInts(mgr + CntOff, after)) return -1;
        for (int k = 0; k < Kinds; k++)
            if (after[k] > before[k]) { m.Spawned++; m.SpawnedByKind[k]++; return k; }
        return -1;
    }

    private void Apply(Mon m, int mode)
    {
        long em = m.Em, mgr = em + MgrOff;
        m.LastTry = Now;
        var capsBefore = new int[Kinds];
        var cnt0 = new int[Kinds];
        ReadInts(mgr + CapOff, capsBefore);
        ReadInts(mgr + CntOff, cnt0);

        // 1. find the kinds the game drops here by dropping one of each (the game refuses kinds by rank and place). To test a
        //    used-up kind, its limit is raised to ground count + 1 first and put back when the drop is refused.
        var tried = new List<string>();
        var testByEff = new int[Kinds];
        for (int k = 0; k < Kinds; k++)
        {
            if (m.InitCaps[k] <= 0) continue;
            int pred = PredictEff(em, k);
            if (m.InitCaps[pred] <= 0 || RowOf(em, k) < 0 || RowOf(em, pred) < 0) continue;
            if (m.Kinds.Exists(p => p.eff == pred)) continue;
            if (!TryRead(mgr + CapOff + 4 * pred, out int capP) || !TryRead(mgr + CntOff + 4 * pred, out int cntP)) continue;
            bool raised = capP <= cntP && TryWriteInt(mgr + CapOff + 4 * pred, cntP + 1);
            int eff = SpawnOne(m, k);
            if (eff < 0 && raised) TryWriteInt(mgr + CapOff + 4 * pred, capP);
            if (eff >= 0 && eff != pred) Write($"NOTE {m.Label}: kind {k} dropped as kind {eff}, expected {pred}");
            tried.Add($"{k}->{(eff >= 0 ? eff.ToString() : "refused")}");
            if (eff >= 0)
            {
                testByEff[eff]++;
                if (!m.Kinds.Exists(p => p.eff == eff)) m.Kinds.Add((k, eff));
            }
        }
        if (m.Kinds.Count == 0)
        {
            Write($"APPLY {m.Label} mode {mode}: no kind could be dropped here (tried {string.Join(" ", tried)}); will try again on a hit after {RetryEvery:0} s");
            return;
        }
        m.Applied = true;
        m.AppliedMode = mode;

        // 2. decide how many of each kind this hit drops and set each limit to ground count + that number.
        //    Mode 1: 10 times the data limit (test drops included). Mode 2: the data limit (up to it on the ground).
        //    Mode 3: exactly 60 in all (test drops included), shared by the data limits, the rest by the largest remainders.
        var cnt = new int[Kinds];
        ReadInts(mgr + CntOff, cnt);
        var plan = new Dictionary<int, int>();
        int sumInit = m.Kinds.Sum(p => m.InitCaps[p.eff]);
        foreach (var (_, eff) in m.Kinds)
        {
            plan[eff] = mode switch
            {
                1 => m.InitCaps[eff] * Mode1Mult,
                2 => m.InitCaps[eff],
                _ => 0,
            };
        }
        if (mode == 3)
        {
            // keep the test drops (one or more of each kind) and share the rest by the data limits
            int rest = Math.Max(0, Mode3Total - m.Kinds.Sum(p => testByEff[p.eff]));
            var share = m.Kinds.Select(p => (eff: p.eff, exact: (double)rest * m.InitCaps[p.eff] / Math.Max(1, sumInit))).ToList();
            foreach (var (eff, exact) in share) plan[eff] = testByEff[eff] + (int)Math.Floor(exact);
            int left3 = Mode3Total - plan.Values.Sum();
            foreach (var (eff, _) in share.OrderByDescending(x => x.exact - Math.Floor(x.exact)).ThenByDescending(x => m.InitCaps[x.eff]))
            {
                if (left3 <= 0) break;
                plan[eff]++; left3--;
            }
        }
        foreach (var (_, eff) in m.Kinds)
        {
            int more = mode == 2 ? plan[eff] - cnt[eff] : plan[eff] - testByEff[eff];   // Mode 2: up to the limit on the ground
            int target = mode == 2 ? Math.Max(plan[eff], cnt[eff]) : cnt[eff] + Math.Max(0, more);
            TryWriteInt(mgr + CapOff + 4 * eff, target);
        }
        var capsAfter = new int[Kinds];
        ReadInts(mgr + CapOff, capsAfter);

        // 3. drop up to the limits over a few frames
        foreach (var (call, eff) in m.Kinds) Queue(m, call, eff);
        int queued = _jobs.Where(j => j.M == m).Sum(j => j.Left);
        m.LastTopUp = Now;
        Write($"APPLY {m.Label} mode {mode}: tried [{string.Join(" ", tried)}] kinds [{string.Join(" ", m.Kinds.Select(p => p.call == p.eff ? $"{p.eff}" : $"{p.call}->{p.eff}"))}] " +
              $"plan [{string.Join(" ", plan.Select(kv => $"{kv.Key}:{kv.Value}"))}] cap [{string.Join(",", capsBefore)}] -> [{string.Join(",", capsAfter)}] " +
              $"cnt before [{string.Join(",", cnt0)}] | test drops {m.Spawned}, queued {queued}");
        if (queued == 0) m.BurstDone = true;
    }

    private bool Queue(Mon m, int call, int eff)
    {
        long mgr = m.Em + MgrOff;
        if (!TryRead(mgr + CapOff + 4 * eff, out int cap) || !TryRead(mgr + CntOff + 4 * eff, out int cnt)) return false;
        int left = Math.Max(0, cap - cnt);
        if (left == 0) return false;
        var j = _jobs.Find(x => x.M == m && x.Eff == eff);
        if (j != null) { j.Left = Math.Max(j.Left, left); return true; }
        _jobs.Add(new Job { M = m, Call = call, Eff = eff, Left = left });
        return true;
    }

    // glowing drops on the ground now (all watched monsters)
    private int GroundTotal()
    {
        int total = 0;
        var c = new int[Kinds];
        foreach (var m in _mons.Values)
            if (m.Valid && !m.Skip && ReadInts(m.Em + MgrOff + CntOff, c)) total += c.Sum();
        return total;
    }

    private void Pump()
    {
        if (_jobs.Count == 0) return;
        int ground = GroundTotal();
        if (ground >= GroundLimit)
        {
            if (!_paused) { _paused = true; Write($"PAUSE: {ground} drops on the ground (limit {GroundLimit}); waiting for them to be picked up"); }
            return;
        }
        if (_paused) { _paused = false; Write($"RESUME: {ground} drops on the ground"); }
        int budget = Math.Min(PerFrame, GroundLimit - ground);
        int idx = 0;
        while (budget > 0 && idx < _jobs.Count)
        {
            var j = _jobs[idx];
            if (j.WaitUntil > Now) { idx++; continue; }
            var m = j.M;
            long mgr = m.Em + MgrOff;
            bool done = j.Left <= 0 || !Alive(m.Em) || !TryRead(mgr + CapOff + 4 * j.Eff, out int cap) ||
                        !TryRead(mgr + CntOff + 4 * j.Eff, out int cnt) || cnt >= cap;
            if (!done)
            {
                budget--;
                int got = SpawnOne(m, j.Call);
                if (got < 0)
                {
                    m.Refused++;
                    j.Refusals++;
                    bool giveUp = j.Refusals >= MaxRefusals;
                    Write($"REFUSED {m.Label} kind {j.Call}: the game did not drop it ({j.Left} left; refusal {j.Refusals} in a row{(giveUp ? ", job ended" : ", retry in 1 s")})");
                    if (giveUp) done = true; else { j.WaitUntil = Now + 1.0; idx++; continue; }
                }
                else { j.Refusals = 0; if (--j.Left <= 0) done = true; }
            }
            if (!done) continue;
            {
                _jobs.RemoveAt(idx);
                // logged once, when the first-hit burst is done (Mode 2 top-ups are counted in the summary)
                if (!m.BurstDone && !_jobs.Exists(x => x.M == m))
                {
                    m.BurstDone = true;
                    Write($"DONE {m.Label}: first-hit burst finished, dropped {m.Spawned} by kind [{string.Join(",", m.SpawnedByKind)}] | now {CapsText(m.Em)}");
                }
            }
        }
    }

    private static string CapsText(long em)
    {
        var cap = new int[Kinds]; var cnt = new int[Kinds];
        long mgr = em + MgrOff;
        return ReadInts(mgr + CapOff, cap) && ReadInts(mgr + CntOff, cnt) ? $"cap[{string.Join(",", cap)}] cnt[{string.Join(",", cnt)}]" : "cap ?";
    }

    // the summary reads no memory (it may run after the monster was cleaned up)
    private void Summary(Mon m, string why)
    {
        if (m.Summarized || !m.Valid || m.Skip && !m.Applied) return;
        m.Summarized = true;
        if (!m.Applied) { Write($"SUMMARY ({why}) {m.Label}: not applied (never hit while on, or no kind could be dropped)", important: true); return; }
        Write($"SUMMARY ({why}) {m.Label}: mode {m.AppliedMode} dropped {m.Spawned} by kind [{string.Join(",", m.SpawnedByKind)}] refused {m.Refused} " +
              $"top-ups {m.TopUps} cap restores {m.Restores} (+{m.RestoredAmount})", important: true);
    }
}
