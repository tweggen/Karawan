using System;
using System.Collections.Generic;
using System.Numerics;
using engine;
using engine.behave.components;
using engine.joyce;
using engine.joyce.components;
using engine.news;
using nogame.modules.fight;
using nogame.modules.osd;

namespace nogame.modules.playerhover;

/**
 * The on-foot touch controls: get in or out, attack, and (KAR-604, combat C5) block and dodge. Each
 * button pushes its action (INPUT_ACTION_PRESSED / _RELEASED), never a fake key.
 *
 * KAR-604: it also watches for taps (TouchTap) and hands them to PlayerLockOn, so WalkController can
 * switch the lock to the fight participant tapped. It sits below ClickModule in the input pipeline,
 * so a finger on a button never reaches it, and above InputController, which still gets the finger
 * for its sticks - a tap is only watched, never consumed.
 */
public class WalkTouchButton : AModule, IInputPart
{
    /** Below ClickModule (20, the buttons), above InputController (0, the sticks). */
    public static float MY_Z_ORDER = 19.5f;

    private List<DefaultEcs.Entity> _buttons;
    private bool _isWatchingTaps;
    private readonly TouchTap _tap = new();


    private static float _now() => Environment.TickCount64 / 1000f;


    public void InputPartOnInputEvent(Event ev)
    {
        if (ev.Type.StartsWith(Event.INPUT_FINGER_PRESSED))
        {
            lock (_lo) _tap.Press(ev.Data2, ev.PhysicalPosition, _now());
        }
        else if (ev.Type.StartsWith(Event.INPUT_FINGER_MOVED))
        {
            lock (_lo) _tap.Move(ev.Data2, ev.PhysicalPosition);
        }
        else if (ev.Type.StartsWith(Event.INPUT_FINGER_RELEASED))
        {
            Vector2? at;
            lock (_lo) at = _tap.Release(ev.Data2, ev.PhysicalPosition, _now());
            if (at.HasValue) PlayerLockOn.RequestTap(at.Value);
        }
    }


    protected override void OnModuleDeactivate()
    {
        IList<DefaultEcs.Entity> buttons;
        bool wasWatching;
        lock (_lo)
        {
            buttons = _buttons;
            _buttons = null;
            wasWatching = _isWatchingTaps;
            _isWatchingTaps = false;
            _tap.Reset();
        }
        if (wasWatching) I.Get<InputEventPipeline>().RemoveInputPart(this);
        _engine.QueueMainThreadAction(() =>
        {
            foreach (var iterEntity in buttons)
            {
                DefaultEcs.Entity entity = iterEntity;
                I.Get<HierarchyApi>().Delete(ref entity);
            }
        });
    }


    private static Func<DefaultEcs.Entity, Event, Vector2, Event> _action(string action)
        => (entity, ev, pos) => CombatTouch.ButtonEvent(action, ev.IsPressed);


    protected override void OnModuleActivate()
    {
        _buttons = new();

        if (CombatTouch.IsTouch())
        {
            _engine.QueueMainThreadAction(() =>
            {
                _buttons.Add(TouchButtons.CreateButton("but_getinout.png", TouchButtons.ButtonsPerRow - 6,
                    TouchButtons.ButtonsPerColumn - 3,
                    (entity, ev, pos) => new Event(
                        ev.IsPressed ? Event.INPUT_BUTTON_PRESSED : Event.INPUT_BUTTON_RELEASED,
                        "<change>")));
                _buttons.Add(TouchButtons.CreateButton("but_accel.png", TouchButtons.ButtonsPerRow - 2,
                    TouchButtons.ButtonsPerColumn - 3,
                    _action(CombatTouch.AttackAction)));
                /*
                 * KAR-604: block beside attack, dodge below it - both under the right thumb.
                 */
                _buttons.Add(TouchButtons.CreateButton(CombatTouch.BlockButton, TouchButtons.ButtonsPerRow - 3,
                    TouchButtons.ButtonsPerColumn - 3,
                    _action(CombatTouch.BlockAction)));
                _buttons.Add(TouchButtons.CreateButton(CombatTouch.DodgeButton, TouchButtons.ButtonsPerRow - 2,
                    TouchButtons.ButtonsPerColumn - 2,
                    _action(CombatTouch.DodgeAction)));
            });
            lock (_lo) _isWatchingTaps = true;
            I.Get<InputEventPipeline>().AddInputPart(MY_Z_ORDER, this);
        }
    }
}
