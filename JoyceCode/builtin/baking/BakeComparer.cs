using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MessagePack;

namespace builtin.baking;

/**
 * KAR-502: compare two bakes by what they hold, not by their bytes.
 *
 * The bytes of a bake said nothing about its content: before KAR-502 two bakes of the same
 * content differed in size, and a Windows bake may differ from a Linux one for a real reason
 * (the importer) or none. This decodes both payloads and walks them side by side, reporting the
 * first place they differ as a path of MessagePack array indices - an object's index is its
 * [Key(n)] - with numbers equal within a tolerance.
 *
 * From the command line: Chushi compare-bakes &lt;file-or-directory&gt; &lt;file-or-directory&gt;.
 */
public static class BakeComparer
{
    /** Numbers closer than this (absolute, or relative to the larger) count as equal. */
    public const double DefaultTolerance = 1e-5;

    /** A model's node tree nests deeper than JsonDocument's default 64 levels (measured). */
    private static readonly JsonDocumentOptions _deep = new() { MaxDepth = 4096 };

    private static readonly MessagePackSerializerOptions _read =
        MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4BlockArray);


    /**
     * Null if <paramref name="a"/> and <paramref name="b"/> hold the same content; else where and
     * how they first differ.
     */
    public static string? FirstDifference(byte[] a, byte[] b, double tolerance = DefaultTolerance)
    {
        if (a.AsSpan().SequenceEqual(b)) return null;
        using var da = JsonDocument.Parse(MessagePackSerializer.ConvertToJson(a, _read), _deep);
        using var db = JsonDocument.Parse(MessagePackSerializer.ConvertToJson(b, _read), _deep);
        return _compare(da.RootElement, db.RootElement, "$", tolerance);
    }


    private static string? _compare(JsonElement a, JsonElement b, string path, double tolerance)
    {
        if (a.ValueKind != b.ValueKind)
        {
            // An integer and a float of the same value are the same number.
            if (a.ValueKind == JsonValueKind.Number || b.ValueKind == JsonValueKind.Number)
                return $"{path}: {_show(a)} vs {_show(b)}";
            return $"{path}: a {a.ValueKind} vs a {b.ValueKind}";
        }
        switch (a.ValueKind)
        {
            case JsonValueKind.Array:
            {
                int na = a.GetArrayLength(), nb = b.GetArrayLength();
                int i = 0;
                foreach (var (ea, eb) in a.EnumerateArray().Zip(b.EnumerateArray()))
                {
                    var d = _compare(ea, eb, $"{path}[{i}]", tolerance);
                    if (d != null) return d;
                    ++i;
                }
                return na == nb ? null : $"{path}: {na} elements vs {nb}";
            }
            case JsonValueKind.Object:
            {
                var pa = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                var pb = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                foreach (var key in pa.Keys.Union(pb.Keys).OrderBy(k => k, StringComparer.Ordinal))
                {
                    if (!pa.TryGetValue(key, out var va)) return $"{path}.{key}: only in the second";
                    if (!pb.TryGetValue(key, out var vb)) return $"{path}.{key}: only in the first";
                    var d = _compare(va, vb, $"{path}.{key}", tolerance);
                    if (d != null) return d;
                }
                return null;
            }
            case JsonValueKind.Number:
            {
                double x = a.GetDouble(), y = b.GetDouble();
                if (x == y || (double.IsNaN(x) && double.IsNaN(y))) return null;
                double diff = Math.Abs(x - y);
                if (diff <= tolerance || diff <= tolerance * Math.Max(Math.Abs(x), Math.Abs(y))) return null;
                return $"{path}: {x} vs {y}";
            }
            case JsonValueKind.String:
                return a.GetString() == b.GetString() ? null : $"{path}: \"{a.GetString()}\" vs \"{b.GetString()}\"";
            default:
                return null;   // true/false/null of the same kind
        }
    }


    private static string _show(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetRawText() : e.ValueKind.ToString();


    /**
     * Compare two bake files, or every mo-/ac- file of two directories by name. Returns one line
     * per file that differs or exists on one side only; empty when all agree.
     */
    public static List<string> Compare(string a, string b, double tolerance = DefaultTolerance)
    {
        var report = new List<string>();
        if (File.Exists(a) && File.Exists(b))
        {
            var d = FirstDifference(File.ReadAllBytes(a), File.ReadAllBytes(b), tolerance);
            if (d != null) report.Add($"{Path.GetFileName(a)}: {d}");
            return report;
        }
        if (!Directory.Exists(a) || !Directory.Exists(b))
            throw new ArgumentException($"compare two files or two directories: '{a}', '{b}'");

        static IEnumerable<string> Bakes(string dir) => Directory.EnumerateFiles(dir)
            .Select(Path.GetFileName).Where(n => n!.StartsWith("mo-") || n.StartsWith("ac-"))!;
        var na = new SortedSet<string>(Bakes(a), StringComparer.Ordinal);
        var nb = new SortedSet<string>(Bakes(b), StringComparer.Ordinal);
        foreach (var name in na.Union(nb))
        {
            if (!nb.Contains(name)) { report.Add($"{name}: only in {a}"); continue; }
            if (!na.Contains(name)) { report.Add($"{name}: only in {b}"); continue; }
            var d = FirstDifference(File.ReadAllBytes(Path.Combine(a, name)), File.ReadAllBytes(Path.Combine(b, name)), tolerance);
            if (d != null) report.Add($"{name}: {d}");
        }
        return report;
    }
}
