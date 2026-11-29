using nogame.modules.story;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-511: the E that opens a conversation must not also choose in it - neither the same press
 * nor its auto-repeat. A select counts only after a release since the node appeared.
 */
public class NarrationSelectGateTests
{
    [Fact]
    public void ThePressThatOpenedTheConversation_AndItsAutoRepeat_DoNotChoose()
    {
        var gate = new NarrationSelectGate();
        gate.OnSelectKey(pressed: true);   // E goes down: <interact> opens the conversation
        gate.OnShown(10.0);                // the first node appears while E is held

        Assert.False(gate.TrySelect(10.0));   // the same press
        Assert.False(gate.TrySelect(10.5));   // auto-repeat
        Assert.False(gate.TrySelect(11.0));

        gate.OnSelectKey(pressed: false);  // let go
        gate.OnSelectKey(pressed: true);
        Assert.True(gate.TrySelect(11.2)); // a fresh press chooses
    }


    [Fact]
    public void OnePress_ChoosesOnce_EvenAcrossTheNextNode()
    {
        var gate = new NarrationSelectGate();
        gate.OnShown(0.0);
        gate.OnSelectKey(pressed: true);
        Assert.True(gate.TrySelect(0.5));

        gate.OnShown(0.6);                 // the next node, the key still down
        Assert.False(gate.TrySelect(0.7)); // repeat of the same press
        gate.OnSelectKey(pressed: false);
        gate.OnSelectKey(pressed: true);
        Assert.True(gate.TrySelect(0.9));
    }


    [Fact]
    public void ANodeShownWithNoKeyHeld_TakesTheFirstPress()
    {
        var gate = new NarrationSelectGate();
        gate.OnShown(5.0);
        gate.OnSelectKey(pressed: true);
        Assert.True(gate.TrySelect(5.1));
    }


    [Fact]
    public void ASwallowedRelease_DoesNotHangTheConversation()
    {
        var gate = new NarrationSelectGate();
        gate.OnSelectKey(pressed: true);
        gate.OnShown(0.0);
        Assert.False(gate.TrySelect(NarrationSelectGate.RearmSeconds - 0.1));
        Assert.True(gate.TrySelect(NarrationSelectGate.RearmSeconds + 0.1));
    }
}
