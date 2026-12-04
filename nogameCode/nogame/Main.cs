using System.Collections.Generic;
using engine;
using engine.joyce;

namespace nogame;

/**
 * This is the main game module.
 * It triggers all other modules required by this game and can
 * handle custom startup code.
 */
public class Main : AModule
{
    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        new SharedModule<engine.Resources>(),

        /*
         * These are game specific.
         */
        new SharedModule<builtin.modules.inventory.PickableDirectory>(),


        new SharedModule<nogame.modules.AutoSave>(),
        new SharedModule<builtin.controllers.InputMapper>(),
        new SharedModule<builtin.tools.CameraWatcher>(),
        new SharedModule<builtin.modules.ScreenComposer>(),
        new SharedModule<nogame.modules.osd.Display>(),
        new SharedModule<engine.news.ClickModule>(),
        new SharedModule<engine.quest.QuestTriggeredModule>(),
        new SharedModule<engine.quest.QuestCompletionModule>(),
        new MyModule<nogame.modules.debugger.DebuggerToggle>(),
        new MyModule<nogame.modules.debugger.TaleOverlayModule>(),
        // Idle unless JOYCE_TEST_SCRIPT / test.script is set: the tests/run-*.sh
        // game smoke scripts (KAR-428). TestRunner activates its own instance.
        new MyModule<engine.testing.TestDriverModule>(),
        // KAR-531: the player's verbs for those scripts (teleport, talk to, arrive); inert without one.
        new MyModule<nogame.testing.TestVerbsModule>(),

    };

    private void _setupScreenComposition()
    {
        uint fbWidth, fbHeight;
        {
            var split = engine.GlobalSettings.Get("nogame.framebuffer.resolution").Split("x");
            fbWidth = uint.Parse(split[0]);
            fbHeight = uint.Parse(split[1]);
        }

        I.Get<ObjectRegistry<engine.joyce.Renderbuffer>>().RegisterFactory(
            "rootscene_3d", 
            name => new engine.joyce.Renderbuffer(name,
                fbWidth, fbHeight
                //480,270
            ));
        
        /*
         * Create the 3d layer for the main game.
         */
        {
            M<builtin.modules.ScreenComposer>().AddLayer(
                "rootscene_3d", 0,
                I.Get<ObjectRegistry<engine.joyce.Renderbuffer>>().Get("rootscene_3d"));
            
        }
    }

    protected override void OnModuleActivate()
    {
        // TXWTODO: Looks a bit out of place, looks more like platform specific.
        I.Get<Boom.ISoundAPI>().SetupDone();
        
        I.Get<engine.gongzuo.API>().AddDefaultBinding("nogame", () => new LuaBindings());
        I.Get<engine.gongzuo.API>().AddDefaultBinding("inv", () => new builtin.modules.inventory.InvLuaBindings());
        I.Get<engine.gongzuo.API>().AddDefaultBinding("questlog", () => new nogame.quests.QuestLuaBindings());
        I.Get<engine.gongzuo.API>().AddDefaultBinding("bindings", () => new builtin.controllers.BindingsLuaBindings());
        
        _setupScreenComposition();

        I.Get<SceneSequencer>().Load();
        I.Get<SceneSequencer>().Run();

        // TXWTODO: This is a nasty way to activate a first module.
        M<modules.osd.Display>().IsModuleActive();
    }
}
