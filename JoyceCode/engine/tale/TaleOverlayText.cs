using System.Globalization;

namespace engine.tale;

/// <summary>
/// The text of the per-NPC TALE debug overlay (S0 W7): two lines,
///
///   role | storylet [T2]
///   g{id} {group name} | trust {Trust[-1]}
///
/// Pure, so the overlay module only decides when to show it. ASCII
/// separators only: the OSD font (Prototype.ttf) has no middle dot.
/// </summary>
public static class TaleOverlayText
{
    /// <summary>The key under which an NPC's trust in the player is stored.</summary>
    public const int PlayerTrustKey = -1;

    public static string Format(NpcSchedule schedule, RuntimeGroup group, bool isTier2)
        => Format(schedule, group, isTier2, null, 0f);


    /**
     * TALE S4-e: with the group's top rival and the tension with it, shown as
     * "vs g7 Name 0.64" behind the group when there is a rival.
     */
    public static string Format(NpcSchedule schedule, RuntimeGroup group, bool isTier2, RuntimeGroup rival, float tension)
    {
        if (schedule == null) return "";

        string role = string.IsNullOrEmpty(schedule.Role) ? "?" : schedule.Role;
        string storylet = string.IsNullOrEmpty(schedule.CurrentStorylet) ? "-" : schedule.CurrentStorylet;
        string line1 = isTier2 ? $"{role} | {storylet} [T2]" : $"{role} | {storylet}";

        string groupPart;
        if (group != null)
        {
            groupPart = string.IsNullOrEmpty(group.Name)
                ? $"g{group.GroupId}"
                : $"g{group.GroupId} {group.Name}";
        }
        else if (schedule.GroupId >= 0)
        {
            /*
             * The schedule names a group the social state does not (yet) know.
             */
            groupPart = $"g{schedule.GroupId}";
        }
        else
        {
            groupPart = "no group";
        }

        string trustPart = schedule.Trust != null && schedule.Trust.TryGetValue(PlayerTrustKey, out float trust)
            ? "trust " + trust.ToString("F2", CultureInfo.InvariantCulture)
            : "trust -";
        // TALE S5-e1b: it holds the secret of a deed the player did for its group.
        if (schedule.Properties != null && schedule.Properties.ContainsKey(SideRules.FactSidedDay)) trustPart += " | secret";

        if (rival != null)
        {
            string rivalName = string.IsNullOrEmpty(rival.Name) ? $"g{rival.GroupId}" : $"g{rival.GroupId} {rival.Name}";
            groupPart += " vs " + rivalName + " " + tension.ToString("F2", CultureInfo.InvariantCulture);
        }

        return $"{line1}\n{groupPart} | {trustPart}";
    }


    /**
     * TALE S5-a (KAR-554): with the NPC's opportunities as a third line, "S: request+situation" -
     * S surfaced, L latent (S5-b's budget, KAR-555: only the surfaced get a marker). Null or empty
     * kinds: no third line.
     */
    public static string Format(NpcSchedule schedule, RuntimeGroup group, bool isTier2, RuntimeGroup rival, float tension,
        string opportunityKinds, bool surfaced = true)
    {
        string text = Format(schedule, group, isTier2, rival, tension);
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(opportunityKinds)) return text;
        return $"{text}\n{(surfaced ? "S" : "L")}: {opportunityKinds}";
    }
}
