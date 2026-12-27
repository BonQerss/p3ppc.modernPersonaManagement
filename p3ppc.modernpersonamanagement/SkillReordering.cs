using p3ppc.InputLibrary.Interfaces;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;
using Reloaded.Mod.Interfaces;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace p3ppc.modernPersonaManagement;

internal unsafe sealed class SkillReordering : IDisposable
{
    private const int LB = 0x400;
    private const int RB = 0x800;
    private const int Back = 0x4000;
    private const int Square = 0x8000;

    private enum Action { None, Left, Right, Pick, PutBack }

    private readonly IReloadedHooks _hooks;
    private readonly IInputHook? _input;
    private IHook<PersonaMenuControlDelegate>? _menuHook;
    private PlaySoundDelegate? _playSound;

    private int _state = -1;
    private long _lastFrame;
    private int _keyboard;
    private int _controller;
    private Action _pending;

    // The skill picked up with Square (F). While it's held the game's NEW tag marks it instead of the real new skills
    private int _picked = -1;
    private nint _pickedPersona;
    private byte _newSkills;

    internal SkillReordering(IReloadedHooks hooks, IModLoader modLoader)
    {
        _hooks = hooks;
        if (modLoader.GetController<IInputHook>()?.TryGetTarget(out var input) == true)
        {
            _input = input;
            _input.OnInput += OnInput;
        }
        else
        {
            Utils.LogError("P3P Input Library isn't loaded, so skills can't be moved.");
        }

        Utils.SigScan("40 53 55 56 57 41 54 41 57 48 81 EC B8 00 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 80 00 00 00 48 0F BF F1 41 0F B7 E9", "PlaySoundEffect", address =>
        {
            _playSound = _hooks.CreateWrapper<PlaySoundDelegate>(address, out _);
        });

        Utils.SigScan("40 53 55 56 57 41 54 41 56 41 57 48 81 EC 90 00 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 80 00 00 00 48 8B F1 49 8B F8", "Persona menu control", address =>
        {
            _menuHook = _hooks.CreateHook<PersonaMenuControlDelegate>(PersonaMenuControl, address).Activate();
        });
    }

    // Input Library calls this while the game reads the pad, so whatever gets consumed here the menu never sees
    private void OnInput(int input, bool risingEdge, bool keyboard)
    {
        ref int last = ref keyboard ? ref _keyboard : ref _controller;
        int pressed = input & ~last;
        last = input;

        // The menu runs every frame, so a gap means it's closed
        if (pressed == 0 || _state != NativeConstants.SkillInfoState || Environment.TickCount64 - _lastFrame > 50)
        {
            return;
        }

        int consumed = 0;
        if ((pressed & (LB | RB)) != 0)
        {
            _pending = (pressed & LB) != 0 ? Action.Left : Action.Right;
            consumed = LB | RB;
        }
        else if ((pressed & Square) != 0)
        {
            _pending = Action.Pick;
            consumed = Square;
        }
        // Back closes the skill screen as usual, unless a skill is held
        else if ((pressed & Back) != 0 && _picked >= 0)
        {
            _pending = Action.PutBack;
            consumed = Back;
        }

        if (consumed != 0)
        {
            _input!.Consume(consumed);
            Utils.LogDebug($"Took button 0x{consumed:X} for {_pending}.");
        }
    }

    // The camp menu reads the return value to know when the Persona menu has finished, so it must be passed back
    private int PersonaMenuControl(nint state, nint result, nint menuAddress)
    {
        PersonaMenu* menu = (PersonaMenu*)menuAddress;
        Action action = _pending;
        _pending = Action.None;

        if (state != 0 && menu != null)
        {
            if (action == Action.PutBack)
            {
                PutBack(Display(menu));
                Sound(0, 0, 0, 2);
            }
            else if (action != Action.None && *(int*)state == NativeConstants.SkillInfoState)
            {
                SkillAction(Display(menu), action);
            }
        }

        int finished = _menuHook!.OriginalFunction(state, result, menuAddress);

        int previous = _state;
        _state = state != 0 && menu != null ? *(int*)state : -1;
        _lastFrame = Environment.TickCount64;
        if (_state != previous)
        {
            Utils.LogDebug($"Persona menu state {previous} -> {_state}.");
        }

        // A held skill is put down as soon as the skill screen closes or shows another Persona
        if (_picked >= 0 && (_state != NativeConstants.SkillInfoState || Display(menu) == null || Display(menu)->Persona != _pickedPersona))
        {
            PutBack(_state == NativeConstants.SkillInfoState ? Display(menu) : null);
        }
        return finished;
    }

    private void SkillAction(SkillDisplay* display, Action action)
    {
        if (display == null || display->Persona == 0)
        {
            return;
        }

        ushort* skills = ((PersonaRecord*)display->Persona)->Skills;
        int learned = 0;
        while (learned < 8 && skills[learned] != 0)
        {
            learned++;
        }

        int cursor = display->SkillCursor;
        if (cursor < 0 || cursor >= learned)
        {
            return;
        }

        switch (action)
        {
            case Action.Left:
            case Action.Right:
                PutBack(display);
                if (learned > 1)
                {
                    int target = (cursor + (action == Action.Left ? -1 : 1) + learned) % learned;
                    Swap(display, skills, cursor, target);
                    display->SkillCursor = (sbyte)target;
                    Sound(0, 0, 0, 0);
                }
                break;

            case Action.Pick when _picked < 0:
                _picked = cursor;
                _pickedPersona = display->Persona;
                _newSkills = display->NewSkills;
                display->NewSkills = (byte)(1 << cursor);
                Sound(0, 0, 0, 1);
                break;

            case Action.Pick when _picked == cursor:
                PutBack(display);
                Sound(0, 0, 0, 2);
                break;

            case Action.Pick:
                int from = _picked;
                PutBack(display);
                Swap(display, skills, from, cursor);
                Sound(0, 2, 0, 5);
                Utils.LogDebug($"Skill {from} swapped with {cursor}.");
                break;
        }
    }

    private void PutBack(SkillDisplay* display)
    {
        if (_picked >= 0 && display != null && display->Persona == _pickedPersona)
        {
            display->NewSkills = _newSkills;
        }
        _picked = -1;
        _pickedPersona = 0;
    }

    // Swaps the skills on the Persona and in the list the screen draws from, so nothing has to be rebuilt
    private static void Swap(SkillDisplay* display, ushort* skills, int a, int b)
    {
        (skills[a], skills[b]) = (skills[b], skills[a]);
        DisplayedSkill* shown = (DisplayedSkill*)((byte*)display + 0xA8);
        (shown[a], shown[b]) = (shown[b], shown[a]);

        int mask = display->NewSkills;
        int bitA = (mask >> a) & 1;
        int bitB = (mask >> b) & 1;
        mask &= ~((1 << a) | (1 << b));
        display->NewSkills = (byte)(mask | (bitA << b) | (bitB << a));
    }

    private static SkillDisplay* Display(PersonaMenu* menu)
    {
        if (menu == null || menu->DisplayTask == 0)
        {
            return null;
        }
        return (SkillDisplay*)((DisplayTask*)menu->DisplayTask)->Inner;
    }

    private void Sound(short type, short channel, short bank, short id) => _playSound?.Invoke(type, channel, bank, id);

    public void Dispose()
    {
        if (_input != null)
        {
            _input.OnInput -= OnInput;
        }
    }

    [Function(CallingConventions.Microsoft)] private delegate int PersonaMenuControlDelegate(nint state, nint result, nint menu);
    [Function(CallingConventions.Microsoft)] private delegate void PlaySoundDelegate(short type, short channel, short bank, short id);
}
