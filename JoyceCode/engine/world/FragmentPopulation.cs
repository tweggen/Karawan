namespace engine.world;


/**
 * KAR-598: what a loaded fragment counts as populated for - the rule Loader.GetPopulatedFragments
 * answers with, and whose loss the loader signals to the spawn operators.
 *
 * A fragment is populated for a kind while it is requested as that kind, not merely because it
 * was loaded as that kind once: a fragment's visibility only gains bits (Fragment.EnsureVisibility),
 * and the loader keeps a fragment while any viewer requests it in any way. So a fragment loaded in
 * 3D and later requested only by the map, in 2D, kept counting as 3D-populated - traffic and NPCs
 * went on spawning there, and TALE never depopulated its city (found in KAR-567).
 *
 * The 3D population has a grace period: it holds until the fragment has gone the loader's
 * KeepFragmentMinTime without a 3D request. The request is not continuous - while the player gets
 * into the ship, the walker's viewer hands over to the ship's, and for a loader round nothing
 * requests the player's own surroundings in 3D. Without the grace that round took the fight the
 * player was getting away from (tale-confront, tale-racket).
 */
public static class FragmentPopulation
{
    /**
     * The kinds a fragment loaded as <paramref name="loadedHow"/> counts as populated for, while
     * viewers request it as <paramref name="requestedHow"/> now (0: not at all).
     * <paramref name="requested3dRecently"/>: some viewer requested it in 3D within the grace
     * period, so it stays populated in 3D.
     */
    public static byte PopulatedHow(byte loadedHow, byte requestedHow, bool requested3dRecently)
        => (byte)(loadedHow & (requestedHow | (requested3dRecently ? FragmentVisibility.Visible3dAny : 0)));


    /** The fragment stopped being populated in 3D: its characters are no longer wanted there. */
    public static bool Lost3d(byte before, byte after)
        => 0 != (before & ~after & FragmentVisibility.Visible3dAny);
}
