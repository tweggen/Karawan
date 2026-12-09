using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace engine;

/// <summary>
/// Fast, runtime-configurable debug output category filter.
///
/// Usage:
///   private static readonly Dc _dc = Dc.Pathfinding;
///   Trace(_dc, $"A* exploring {j.Position}");
///
/// Configuration key pattern in nogame.globalSettings.json:
///   "debug.category.pathfinding": "true"
///
/// Thread safety:
///   Reads are plain array loads (benign races acceptable — worst case is one stale frame).
///   Writes via SetCategory() use Volatile.Write to flush the store buffer.
/// </summary>
public static class DebugFilter
{

    private static bool[] _initializeArray()
    {
        var arr = new bool[(int)Dc._Count];
        
        /*
         * Hard coded debugging helpers
         */
        arr[(int)Dc.AssetLoading] = true;

        return arr;
    }
    
    // The single backing array. Plain bool[] — reads are atomic by ECMA spec §I.12.6.6.
    private static readonly bool[] _enabled = _initializeArray();

    /// <summary>
    /// Hot-path check. Inlined by JIT. Single array-bounds-check + load.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Is(Dc category) => _enabled[(int)category];

    /// <summary>
    /// Set a category at runtime. Uses Volatile.Write to ensure cross-thread visibility.
    /// Call from console commands, tests, or the GlobalSettings loader.
    /// </summary>
    public static void SetCategory(Dc category, bool enabled)
        => Volatile.Write(ref _enabled[(int)category], enabled);

    /// <summary>
    /// Scan the Props dictionary and apply all "debug.category.*" entries.
    /// Called once from Props._whenLoaded() after the properties system is initialized.
    /// </summary>
    public static void ApplyFromProperties()
    {
        // Iterate all known categories by name
        var names = Enum.GetNames<Dc>();
        foreach (var name in names)
        {
            if (name == "_Count") continue;

            // Key convention: "debug.category.pathfinding" (lowercase name)
            string key = $"debug.category.{name.ToLowerInvariant()}";
            object val = Props.Find(key, false);
            if (val is bool enabled)
            {
                if (Enum.TryParse<Dc>(name, out var dc))
                {
                    Volatile.Write(ref _enabled[(int)dc], enabled);
                }
            }
        }

        ApplyOverrides(Environment.GetEnvironmentVariable(OverrideVariable));
    }


    /// <summary>
    /// KAR-559: categories a run turns on (or, prefixed with '-', off) without editing
    /// nogame.properties.json - the headless game scripts in CI set it, so a failure there comes
    /// with the TALE traces that explain it. Applied after the properties, so it wins.
    /// </summary>
    public const string OverrideVariable = "JOYCE_DEBUG_CATEGORIES";


    /// <summary>
    /// Apply a comma-separated list of category names (case-insensitive; "-name" turns one off).
    /// Unknown names are ignored. Returns how many were applied.
    /// </summary>
    public static int ApplyOverrides(string list)
    {
        if (string.IsNullOrWhiteSpace(list)) return 0;
        int applied = 0;
        foreach (var raw in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool on = !raw.StartsWith('-');
            string name = on ? raw : raw.Substring(1);
            if (name == "_Count" || !Enum.TryParse<Dc>(name, ignoreCase: true, out var dc)) continue;
            Volatile.Write(ref _enabled[(int)dc], on);
            ++applied;
        }
        return applied;
    }
}
