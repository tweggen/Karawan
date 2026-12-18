using engine.joyce;

namespace nogame.characters;

public class CharacterModelDescription
{
    public string WalkAnimName { get; set; } //= "Walk_Male";
    public string RunAnimName { get; set; } //= "Run_InPlace";
    public string IdleAnimName { get; set; } // "Idle_Generic";
    public string JumpAnimName { get; set; } //= "Standing_Jump";

    /** KAR-601: the player's dodge; a stopgap until there is a roll clip. Null: the jump clip. */
    public string DodgeAnimName { get; set; }
    
    public string DeathAnimName { get; set; } //= "Death_FallForwards";

    public string PunchRightAnim { get; set; } //= "Punch_RightHand";
    public string PunchLeftAnim { get; set; } //= "Punch_LeftHand";
    
    // Preferred: pack name resolved via AnimationPackRegistry (e.g. "locomotion", "full").
    // When set, EntityCreator resolves this to the actual animation URLs via the registry.
    // AnimationUrls is the legacy fallback when no pack name is given.
    public string AnimationPackName { get; set; }

    public string AnimationUrls { get; set; } //= "Idle_Generic.fbx;Run_InPlace.fbx;Walk_Male.fbx;Running_Jump.fbx;Standing_Jump.fbx;Punch_LeftHand.fbx;Punch_RightHand.fbx;Death_FallForwards.fbx";

    public string CPUNodes { get; set; } //= "MiddleFinger2_R;MiddleFinger2_L";

    public string ModelBaseBone { get; set; } //= "Root_M";
    
    public string ModelUrl { get; set;  } //= "man_casual_Rig.fbx";

    public string Scale { get; set; } = "1";

    public DefaultEcs.Entity EntityAnimations { get; set; } = default;
    public Model Model { get; set; } = null;
    
    /**
     * This is a hack to communiate the actual used AnimationState.
     * TXWTODO: Remove me. 
     */
    public AnimationState AnimationState { get; set; } = null;
    
    public InstantiateModelParams? InstantiateModelParams { get; set; } = null;

    public float PhysicsDistance { get; set; } = 10f;
}