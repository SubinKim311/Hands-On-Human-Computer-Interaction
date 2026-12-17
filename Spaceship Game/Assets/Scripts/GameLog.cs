using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// The data of one game (one file per game), for the study: written on the device, in
/// Application.persistentDataPath/GameData/, named by the date and time the game started (e.g. 2026-12-07_14-32-05.csv).
/// On the Quest: Android/data/(package)/files/GameData/, to copy over USB (GetGameData.bat, at the project's root).
/// Saved again at the end, every 30 seconds and when the app is paused or closed: a game cut short still has its file.
/// CSV with ";" between the columns and "." for decimals. Times "at (s)" are mission time: seconds since the clock
/// started (first push on the throttle); durations are real seconds.
/// </summary>
public static class GameLog
{
    /// <summary>The player's name, asked once before the first game (kept for the next ones). Null: not asked yet; empty: left blank.</summary>
    public static string PlayerName;

    /// <summary>Mission time now, in seconds (set by GameSession).</summary>
    public static float Clock;

    class Repair
    {
        public float BrokenAt, StartedAt = -1f;     // Mission time
        public string Task;
        public float Broken, Start = -1f, TutorialDone = -1f, Found = -1f, TaskDone = -1f, End = -1f; // Real time
        public float Distance;                      // VR: moved in space (m)
        public int WrongTurns;                      // noVR: full headset turns at the wrong place
        public float ChairTurns;                    // noVR: turns around the chair before finding the damage
    }

    class Hit
    {
        public float At, Speed, Damage, Real;
    }

    static bool s_Recording;
    static bool s_Finished;
    static string s_Path;
    static int s_Game;
    static int s_Minutes;
    static DateTime s_Start, s_End;
    static float s_BeginReal;
    static float s_FirstThrottle = -1f;
    static int s_Coins;
    static float s_AverageSpeed, s_MovingSpeed, s_Distance, s_TopSpeed;
    static readonly List<Repair> s_Repairs = new List<Repair>();
    static readonly List<Hit> s_Hits = new List<Hit>();
    static readonly List<(float time, float speed)> s_Speeds = new List<(float, float)>();
    static readonly List<float> s_CoinTimes = new List<float>();
    static readonly Dictionary<int, float> s_LastTouch = new Dictionary<int, float>(); // Asteroid -> last contact (real time)
    static float s_NextSave;

    const float k_HitAgainAfter = 3f; // The same asteroid counts as a new hit after this long without touching it
    static float Now => Time.realtimeSinceStartup;
    static Repair Current => s_Repairs.Count > 0 && s_Repairs[s_Repairs.Count - 1].End < 0f ? s_Repairs[s_Repairs.Count - 1] : null;

    /// <summary>A new game starts (game 1 = VR, 2 = noVR; mission time chosen in minutes).</summary>
    public static void Begin(int game, int minutes)
    {
        s_Recording = true;
        s_Finished = false;
        s_Game = game;
        s_Minutes = minutes;
        s_Start = s_End = DateTime.Now;
        s_BeginReal = Now;
        s_FirstThrottle = -1f;
        s_Coins = 0;
        s_AverageSpeed = s_MovingSpeed = s_Distance = s_TopSpeed = 0f;
        s_Repairs.Clear();
        s_Hits.Clear();
        s_Speeds.Clear();
        s_CoinTimes.Clear();
        s_LastTouch.Clear();
        Clock = 0f;
        var folder = Path.Combine(Application.persistentDataPath, "GameData");
        Directory.CreateDirectory(folder);
        s_Path = Path.Combine(folder, s_Start.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".csv");
        Save();
    }

    /// <summary>The time is up: the file is complete.</summary>
    public static void Finish()
    {
        if (!s_Recording)
            return;
        // A repair not finished stays without an end (its durations left blank).
        s_Finished = true;
        Save();
        s_Recording = false;
        Debug.Log("Game data saved: " + s_Path);
    }

    // ---------------------------------------------------------------- During the game

    /// <summary>The first push on the throttle (the mission clock starts).</summary>
    public static void FirstThrottle()
    {
        if (s_Recording && s_FirstThrottle < 0f)
            s_FirstThrottle = Now - s_BeginReal;
    }

    /// <summary>A coin was collected, worth these points.</summary>
    public static void Coin(int points)
    {
        if (!s_Recording)
            return;
        s_Coins += points;
        s_CoinTimes.Add(Clock);
    }

    /// <summary>Name of a space walk task, for the file.</summary>
    public static string TaskName(RepairTask task) => task switch
    {
        HullPatchTask _ => "Hull piece",
        ScrewTask _ => "Screw",
        ShardTask _ => "Asteroid shard",
        _ => task != null ? task.GetType().Name : "",
    };

    /// <summary>
    /// The ship touches this asteroid (every frame it does), at this speed: one hit per contact, not one per frame
    /// (the same asteroid counts again only after a few seconds without touching it).
    /// </summary>
    public static void AsteroidTouched(UnityEngine.Object asteroid, float speed)
    {
        if (!s_Recording || asteroid == null)
            return;
        var id = asteroid.GetInstanceID();
        if (!s_LastTouch.TryGetValue(id, out var last) || Now - last > k_HitAgainAfter)
            s_Hits.Add(new Hit { At = Clock, Speed = speed, Real = Now });
        s_LastTouch[id] = Now;
    }

    /// <summary>Damage taken (health points), from the latest hit.</summary>
    public static void Damage(float amount)
    {
        if (s_Recording && s_Hits.Count > 0)
            s_Hits[s_Hits.Count - 1].Damage += amount;
    }

    public static void Speed(float time, float speed)
    {
        if (s_Recording)
            s_Speeds.Add((time, speed));
    }

    /// <summary>
    /// Average speed over the whole mission and only while the ship moves (not stopped, broken or repaired),
    /// distance flown, top speed.
    /// </summary>
    public static void Movement(float average, float whileMoving, float distance, float topSpeed)
    {
        s_AverageSpeed = average;
        s_MovingSpeed = whileMoving;
        s_Distance = distance;
        s_TopSpeed = topSpeed;
    }

    // ---------------------------------------------------------------- Repairs

    public static void ShipBroken()
    {
        if (s_Recording)
            s_Repairs.Add(new Repair { BrokenAt = Clock, Broken = Now });
    }

    /// <summary>The pilot asked for the repair.</summary>
    public static void RepairStarted()
    {
        var repair = Current;
        if (repair == null || repair.Start >= 0f)
            return;
        repair.StartedAt = Clock;
        repair.Start = Now;
    }

    /// <summary>VR: the task the space walk asks for (hull piece, screw, asteroid shard). noVR: "Real world".</summary>
    public static void RepairTask(string task)
    {
        if (Current != null)
            Current.Task = string.IsNullOrEmpty(Current.Task) ? task : Current.Task + " + " + task;
    }

    /// <summary>noVR: the tutorial has been read (the player stood up).</summary>
    public static void RepairTutorialDone()
    {
        if (Current != null && Current.TutorialDone < 0f)
            Current.TutorialDone = Now;
    }

    /// <summary>The place to repair is found (VR: the player is next to the station; noVR: facing the damage).</summary>
    public static void RepairFound()
    {
        if (Current != null && Current.Found < 0f)
            Current.Found = Now;
    }

    /// <summary>VR: the player moved this far in space.</summary>
    public static void RepairMoved(float distance)
    {
        if (Current != null)
            Current.Distance += distance;
    }

    /// <summary>noVR: a full turn of the headset at the wrong place.</summary>
    public static void RepairWrongTurn()
    {
        if (Current != null)
            Current.WrongTurns++;
    }

    /// <summary>noVR: turns around the chair so far (until the damage is found).</summary>
    public static void RepairChairTurns(float turns)
    {
        if (Current != null && Current.Found < 0f)
            Current.ChairTurns = turns;
    }

    /// <summary>The task itself is done (the player still has to come back to the seat).</summary>
    public static void RepairTaskDone()
    {
        if (Current != null && Current.TaskDone < 0f)
            Current.TaskDone = Now;
    }

    /// <summary>Back in the seat, the ship repaired.</summary>
    public static void Repaired()
    {
        var repair = Current;
        if (repair == null)
            return;
        if (repair.TaskDone < 0f)
            repair.TaskDone = Now;
        repair.End = Now;
        Save();
    }

    // ---------------------------------------------------------------- File

    /// <summary>Saves now and then while playing (a game cut short keeps most of its data).</summary>
    public static void Tick()
    {
        if (s_Recording && Now >= s_NextSave)
            Save();
    }

    /// <summary>Writes the file again with everything so far (the app is paused, closed...).</summary>
    public static void Save()
    {
        if (string.IsNullOrEmpty(s_Path))
            return;
        s_NextSave = Now + 30f;
        if (s_Recording)
            s_End = DateTime.Now;

        var c = CultureInfo.InvariantCulture;
        var vr = s_Game == 1;
        string F(float value) => value.ToString("0.0", c);
        string D(float from, float to) => from >= 0f && to >= 0f ? F(to - from) : "";
        var csv = new StringBuilder();
        void Row(params string[] cells) => csv.AppendLine(string.Join(";", Array.ConvertAll(cells, Cell)));

        Row("Player", PlayerName ?? "");
        Row("Game", vr ? "VR" : "noVR");
        Row("Start", s_Start.ToString("yyyy-MM-dd HH:mm:ss", c));
        Row("End", s_End.ToString("yyyy-MM-dd HH:mm:ss", c));
        Row("Finished", s_Finished ? "yes" : "no (cut short)");
        Row("Mission time chosen (min)", s_Minutes.ToString(c));
        Row("Time before first throttle (s)", s_FirstThrottle >= 0f ? F(s_FirstThrottle) : "");
        Row("Coins", s_Coins.ToString(c));
        Row("Repairs needed", s_Repairs.Count.ToString(c));
        Row("Asteroid hits", s_Hits.Count.ToString(c));
        Row("Average speed (m/s)", F(s_AverageSpeed));
        Row("Average speed while moving (m/s)", F(s_MovingSpeed));
        Row("Top speed (m/s)", F(s_TopSpeed));
        Row("Distance flown (m)", F(s_Distance));

        // Finding: from the repair request (noVR: from the end of the tutorial) to the place found.
        // Doing the task: from then to the task done.
        csv.AppendLine();
        Row("Repairs");
        if (vr)
            Row("#", "Broken at (s)", "Repair started at (s)", "Waited before repair (s)", "Task", "Finding (s)", "Doing the task (s)",
                "Back in seat (s)", "Total (s)", "Distance moved (m)");
        else
            Row("#", "Broken at (s)", "Repair started at (s)", "Waited before repair (s)", "Task", "Tutorial (s)", "Finding (s)",
                "Doing the task (s)", "Back in seat (s)", "Total (s)", "Turns around the chair", "Wrong headset turns");
        for (var i = 0; i < s_Repairs.Count; i++)
        {
            var r = s_Repairs[i];
            var searchFrom = r.TutorialDone >= 0f ? r.TutorialDone : r.Start;
            var taskFrom = r.Found >= 0f ? r.Found : searchFrom;
            var started = r.StartedAt >= 0f ? F(r.StartedAt) : "";
            var waited = D(r.Broken, r.Start);
            if (vr)
                Row((i + 1).ToString(c), F(r.BrokenAt), started, waited, r.Task ?? "", D(searchFrom, r.Found), D(taskFrom, r.TaskDone),
                    D(r.TaskDone, r.End), D(r.Start, r.End), F(r.Distance));
            else
                Row((i + 1).ToString(c), F(r.BrokenAt), started, waited, r.Task ?? "", D(r.Start, r.TutorialDone), D(searchFrom, r.Found),
                    D(taskFrom, r.TaskDone), D(r.TaskDone, r.End), D(r.Start, r.End), F(r.ChairTurns), r.WrongTurns.ToString(c));
        }

        csv.AppendLine();
        Row("Asteroid hits");
        Row("#", "Time (s)", "Speed (m/s)", "Damage (%)");
        for (var i = 0; i < s_Hits.Count; i++)
            Row((i + 1).ToString(c), F(s_Hits[i].At), F(s_Hits[i].Speed), F(s_Hits[i].Damage));

        csv.AppendLine();
        Row("Speed every 2 s");
        Row("Time (s)", "Speed (m/s)");
        foreach (var (time, speed) in s_Speeds)
            Row(F(time), F(speed));

        csv.AppendLine();
        Row("Coins collected");
        Row("#", "Time (s)");
        for (var i = 0; i < s_CoinTimes.Count; i++)
            Row((i + 1).ToString(c), F(s_CoinTimes[i]));

        try
        {
            File.WriteAllText(s_Path, csv.ToString(), new UTF8Encoding(true)); // With BOM: names with accents open fine in Excel
        }
        catch (Exception e)
        {
            Debug.LogWarning("Game data could not be saved: " + e.Message);
        }
    }

    // A cell with ";" or quotes in it (a name...) stays one cell.
    static string Cell(string value) =>
        value.IndexOfAny(new[] { ';', '"', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
