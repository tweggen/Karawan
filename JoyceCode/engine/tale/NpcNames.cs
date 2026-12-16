using System;
using System.Collections.Generic;
using builtin.tools;

namespace engine.tale;


/// <summary>
/// TALE S5-d (KAR-557; docs/tale/plans/done/TALE-S5-SURFACING.md §3.5d): which character model an
/// NPC wears. The one pick of the model, shared by the game's citizen factory and the name, so the
/// name always fits the model (and the lift passenger's stand-in, KAR-526, still looks the same).
/// </summary>
public static class NpcLooks
{
    /// <summary>
    /// The police uniforms. Only a role that lists them wears them - the Police Officer
    /// (<c>authority</c> in nogame.roles.json); KAR-583: a hustler in uniform that fought back read
    /// as an officer that ran away.
    /// </summary>
    public static readonly IReadOnlyList<string> PoliceModels = new[]
    {
        "man_police_Rig.fbx",
        "woman_police_Rig.fbx"
    };


    /// <summary>Is <paramref name="modelFile"/> a police uniform?</summary>
    public static bool IsPoliceUniform(string modelFile)
    {
        foreach (var m in PoliceModels) if (m == modelFile) return true;
        return false;
    }


    /// <summary>The pool when a role names none: no police uniform. Every file carries a man_/woman_ prefix.</summary>
    public static readonly IReadOnlyList<string> DefaultModels = new[]
    {
        "man_business_Rig.fbx",
        "man_casual_Rig.fbx",
        "man_coat_winter_Rig.fbx",
        "man_scientist_Rig.fbx",
        "woman_actionhero_Rig.fbx",
        "woman_carpenter_Rig.fbx",
        "woman_doctor_Rig.fbx",
        "woman_large_Rig.fbx",
        "woman_mechanic_Rig.fbx",
        "woman_race_car_driver_Rig.fbx"
    };


    /*
     * The pool the default draw has always been made over, police uniforms included (KAR-583). The
     * draw stays the same so that every NPC who did not draw a uniform keeps its look; one who did is
     * given a model of the same sex from DefaultModels instead, chosen by the rest of that same draw,
     * so its first name (which follows the sex, NpcNames.Of) stays the same as well.
     */
    private static readonly IReadOnlyList<string> _drawnOver = new[]
    {
        "man_business_Rig.fbx",
        "man_casual_Rig.fbx",
        "man_coat_winter_Rig.fbx",
        "man_police_Rig.fbx",
        "man_scientist_Rig.fbx",
        "woman_actionhero_Rig.fbx",
        "woman_carpenter_Rig.fbx",
        "woman_doctor_Rig.fbx",
        "woman_large_Rig.fbx",
        "woman_mechanic_Rig.fbx",
        "woman_police_Rig.fbx",
        "woman_race_car_driver_Rig.fbx"
    };


    /// <summary>The model file from <paramref name="pool"/> (the default pool when null or empty), one draw of <paramref name="rnd"/>.</summary>
    public static string ModelFile(RandomSource rnd, IList<string> pool = null)
    {
        // The same draw CharacterModelDescriptionFactory always made, so existing NPCs keep their look.
        if (pool is { Count: > 0 }) return pool[Math.Min((int)(rnd.GetFloat() * pool.Count), pool.Count - 1)];

        float f = rnd.GetFloat() * _drawnOver.Count;
        int i = Math.Min((int)f, _drawnOver.Count - 1);
        string drawn = _drawnOver[i];
        if (!IsPoliceUniform(drawn)) return drawn;

        bool male = IsMale(drawn);
        var sameSex = new List<string>();
        foreach (var m in DefaultModels) if (IsMale(m) == male) sameSex.Add(m);
        float rest = Math.Clamp(f - i, 0f, 1f);
        return sameSex[Math.Min((int)(rest * sameSex.Count), sameSex.Count - 1)];
    }


    /// <summary>A man's model: the file name starts with "man" (as the walk animation has always read it).</summary>
    public static bool IsMale(string modelFile) => modelFile != null && modelFile.StartsWith("man", StringComparison.Ordinal);
}


/// <summary>
/// TALE S5-d (owner D4): generated NPC names. Derived from the NPC's seed key with its own "-name"
/// stream, never saved; the first name follows the model's man_/woman_ prefix. Content in code, as
/// for groups (GroupNameGenerator): no new include under models/nogame.json.
/// </summary>
public static class NpcNames
{
    public static readonly IReadOnlyList<string> Women = new[]
    {
        "Mara", "Ines", "Yara", "Lena", "Amira", "Noor", "Tess", "Kiri", "Sana", "Rosa",
        "Ada", "Mei", "Zora", "Lia", "Nadia", "Vera", "Juna", "Esi", "Hana", "Dalia"
    };

    public static readonly IReadOnlyList<string> Men = new[]
    {
        "Tomas", "Idris", "Rafe", "Jonah", "Kenji", "Omar", "Luca", "Daan", "Emeka", "Pavel",
        "Ravi", "Teo", "Bram", "Samir", "Niko", "Joss", "Arlo", "Kofi", "Milan", "Yusuf"
    };

    public static readonly IReadOnlyList<string> Surnames = new[]
    {
        "Okafor", "Varga", "Lindqvist", "Moreau", "Haddad", "Tanaka", "Reyes", "Novak", "Achebe", "Sorensen",
        "Petrov", "Kaya", "Duarte", "Mensah", "Brandt", "Castillo", "Iqbal", "Holm", "Ferreira", "Sato",
        "Quinn", "Abara", "Vance", "Ruiz", "Weller", "Osei", "Marsh", "Khoury", "Dalca", "Ng"
    };


    /// <summary>
    /// The full name of the NPC whose seed key is <paramref name="seedKey"/> (cluster key + "-npc-" +
    /// NpcIndex; a stand-in's fallback key otherwise) wearing <paramref name="modelFile"/>.
    /// </summary>
    public static string Of(string seedKey, string modelFile)
    {
        var rnd = RandomSource.Mixed((seedKey ?? "") + "-name");
        var firsts = NpcLooks.IsMale(modelFile) ? Men : Women;
        string first = firsts[_index(rnd, firsts.Count)];
        string last = Surnames[_index(rnd, Surnames.Count)];
        return $"{first} {last}";
    }


    // RandomSource.GetInt(n) may return n itself.
    private static int _index(RandomSource rnd, int n) => Math.Min(rnd.GetInt(n), n - 1);


    /// <summary>"Mara" of "Mara Okafor"; empty for none.</summary>
    public static string FirstName(string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return "";
        int i = fullName.IndexOf(' ');
        return i < 0 ? fullName : fullName.Substring(0, i);
    }
}
