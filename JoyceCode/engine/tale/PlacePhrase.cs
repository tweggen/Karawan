using System;
using System.Numerics;

namespace engine.tale;


/// <summary>
/// TALE S5-d (KAR-557; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.5c): how a speaker names a
/// place, since places have no names: what it is (its Type/ShopType), the compass direction from the
/// speaker, and a coarse distance - "down at the bar a few streets north". +Z is north, +X east (as
/// nogame.intercity names its stations). Pure; the phrase table is S5-d content.
/// </summary>
public static class PlacePhrase
{
    /// <summary>Closer than this, the place is "just round here": no direction.</summary>
    public const float NearBy = 60f;
    /// <summary>Up to this, "a few streets"; beyond it "across town".</summary>
    public const float FewStreets = 400f;


    /// <summary>What a location is called, with its article: "the bar", "a diner", "their place".</summary>
    public static string WhatOf(Location location)
    {
        if (location == null) return "somewhere";
        switch (location.ShopType)
        {
            case "Drink": return "the bar";
            case "Eat": return "the diner";
            case "Game2": return "the arcade";
        }
        return location.Type switch
        {
            "home" => "their place",
            "workplace" => "their work",
            "shop" => "the shops",
            "social_venue" => "the hangout",
            "street_segment" => "the street corner",
            _ => "somewhere"
        };
    }


    /// <summary>"north", "south-east", ... from <paramref name="from"/> to <paramref name="to"/> (eight points).</summary>
    public static string DirectionOf(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dz = to.Z - from.Z;
        if (dx == 0f && dz == 0f) return "";
        // 0 = north, clockwise in eighths.
        double angle = Math.Atan2(dx, dz);
        int octant = (int)Math.Round(angle / (Math.PI / 4.0));
        octant = ((octant % 8) + 8) % 8;
        return octant switch
        {
            0 => "north",
            1 => "north-east",
            2 => "east",
            3 => "south-east",
            4 => "south",
            5 => "south-west",
            6 => "west",
            _ => "north-west"
        };
    }


    /// <summary>
    /// The whole phrase: "at the bar just round here", "down at the diner a few streets north",
    /// "at their place across town, south-west".
    /// </summary>
    public static string Of(Location location, Vector3 speakerPosition)
    {
        string what = WhatOf(location);
        if (location == null) return what;
        var at = location.EntryPosition != Vector3.Zero ? location.EntryPosition : location.Position;
        float dx = at.X - speakerPosition.X, dz = at.Z - speakerPosition.Z;
        float d = MathF.Sqrt(dx * dx + dz * dz);
        if (d < NearBy) return $"at {what} just round here";
        string dir = DirectionOf(speakerPosition, at);
        return d <= FewStreets
            ? $"down at {what} a few streets {dir}"
            : $"at {what} across town, {dir}";
    }
}
