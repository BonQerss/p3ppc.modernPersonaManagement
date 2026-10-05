using p3ppc.modernPersonaManagement.Configuration;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;
using Reloaded.Mod.Interfaces;
using System.Threading;

namespace p3ppc.modernPersonaManagement;

internal unsafe sealed class PersonaManagementController : IDisposable
{
    private const int InputLB = 0x0400;
    private const int InputRB = 0x0800;
    private const int InputContextLifetimeMs = 250;

    private readonly IReloadedHooks _hooks;
    private readonly InputLibraryBridge _input;
    private IHook<PersonaMenuControlDelegate>? _menuHook;
    private IHook<PersonaCycleInputDelegate>? _personaCycleInputHook;
    private PersonaListRefreshDelegate? _refreshPersonaList;
    private GenerateDisplayDelegate? _generateDisplay;
    private nint _equippedPersonaSlot;
    private PersonaRecord* _personaStock;
    private long _lastMenuPoll;
    private int _keyboardMask;
    private int _controllerMask;
    private int _pendingMove;
    private int _suppressNativePersonaCycle;
    private int _resolvedTargets;
    private bool _disposed;

    internal bool IsInitialized => Volatile.Read(ref _resolvedTargets) == 5 && _menuHook != null && _personaCycleInputHook != null;

    internal PersonaManagementController(IReloadedHooks hooks, IModLoader modLoader)
    {
        _hooks = hooks;
        _input = new InputLibraryBridge(modLoader);
    }

    internal void Initialise()
    {
        RegisterScans();
        _input.Input += OnInput;
        if (!_input.TryStart())
        {
            Utils.LogError("Input Library is not ready, so Persona input is off.");
        }
    }

    private void RegisterScans()
    {
        Utils.SigScan("0F B7 05 ?? ?? ?? ?? 48 8D 0D ?? ?? ?? ?? BF 04 00 00 00 66 89 83 F8 07 00 00", "Persona storage", address =>
        {
            _equippedPersonaSlot = (nint)Utils.GetGlobalAddress((nuint)(address + 3));
            _personaStock = (PersonaRecord*)Utils.GetGlobalAddress((nuint)(address + 10));
            MarkResolved();
        });

        Utils.SigScan("40 53 48 83 EC 20 48 8B D9 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 8B 83 D8 00 00 00", "Persona list refresh", address =>
        {
            _refreshPersonaList = _hooks.CreateWrapper<PersonaListRefreshDelegate>(address, out _);
            MarkResolved();
        });

        Utils.SigScan("E8 ?? ?? ?? ?? 41 8B D7 48 8B CF E8 ?? ?? ?? ?? 48 8B 8F 50 07 00 00 BA 00 00 04 00 E8 ?? ?? ?? ?? 45 8B CF", "Persona display refresh", address =>
        {
            nint target = Utils.ResolveCallTarget(address);
            if (target == 0)
            {
                Utils.LogError("The Persona display refresh could not be found.");
                return;
            }
            
            _generateDisplay = _hooks.CreateWrapper<GenerateDisplayDelegate>(target, out _);
            MarkResolved();
        });

        Utils.SigScan("48 89 5C 24 18 48 89 74 24 20 57 48 83 EC 70 48 8B 05 ?? ?? ?? ?? " + "48 33 C4 48 89 44 24 60 48 8B D9 48 8B F2", "Persona shoulder-cycle input", address =>
        {
            _personaCycleInputHook = _hooks.CreateHook<PersonaCycleInputDelegate>(PersonaCycleInput, address).Activate();
            MarkResolved();
        });

        Utils.SigScan("40 53 55 56 57 41 54 41 56 41 57 48 81 EC 90 00 00 00 " + "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 80 00 00 00 48 8B F1 49 8B F8", "Persona menu control", address =>
        {
            _menuHook = _hooks.CreateHook<PersonaMenuControlDelegate>(PersonaMenuControl, address).Activate();
            MarkResolved();
        });
    }

    private void MarkResolved()
    {
        if (Interlocked.Increment(ref _resolvedTargets) == 5)
        {
            Utils.Log("Persona management is ready for LB and RB input.");
        }
    }

    private void OnInput(int input, bool risingEdge, bool keyboard)
    {
        int current = risingEdge ? input : 0;
        int old = keyboard ? Interlocked.Exchange(ref _keyboardMask, current) : Interlocked.Exchange(ref _controllerMask, current);
        int pressed = current & ~old;

        if (pressed == 0 || Environment.TickCount64 - Volatile.Read(ref _lastMenuPoll) > InputContextLifetimeMs)
        {
            return;
        }

        if ((pressed & InputLB) != 0)
        {
            Interlocked.CompareExchange(ref _pendingMove, -1, 0);
        }
        else if ((pressed & InputRB) != 0)
        {
            Interlocked.CompareExchange(ref _pendingMove, 1, 0);
        }
    }

    private void PersonaMenuControl(nint state, nint result, nint menuAddress)
    {
        if (state == 0 || menuAddress == 0)
        {
            Volatile.Write(ref _lastMenuPoll, 0);
            Interlocked.Exchange(ref _pendingMove, 0);
            _menuHook!.OriginalFunction(state, result, menuAddress);
            return;
        }

        int stateId = *(int*)state;
        bool acceptsInput = stateId is NativeConstants.PersonaListState or NativeConstants.SkillInfoState;
        Volatile.Write(ref _lastMenuPoll, acceptsInput ? Environment.TickCount64 : 0);

        int direction = acceptsInput ? Interlocked.Exchange(ref _pendingMove, 0) : 0;

        bool consumeNativePersonaCycle = direction != 0 && stateId == NativeConstants.SkillInfoState && IsInitialized;

        if (consumeNativePersonaCycle)
        {
            Interlocked.Exchange(ref _suppressNativePersonaCycle, 1);
        }

        if (direction != 0 && IsInitialized)
        {
            PersonaMenu* menu = (PersonaMenu*)menuAddress;
            if (stateId == NativeConstants.PersonaListState)
            {
                MovePersona(menu, direction);
            }
            else
            {
                MoveSkill(menu, direction);
            }
        }

        try
        {
            _menuHook!.OriginalFunction(state, result, menuAddress);
        }
        finally
        {
            if (consumeNativePersonaCycle)
            {
                Interlocked.Exchange(ref _suppressNativePersonaCycle, 0);
            }
        }
    }

    private void PersonaCycleInput(nint menuAddress, nint state)
    {
        if (Interlocked.Exchange(ref _suppressNativePersonaCycle, 0) != 0)
        {
            Utils.LogDebug("LB or RB was used to move a skill.");
            return;
        }

        _personaCycleInputHook!.OriginalFunction(menuAddress, state);
    }

    private void MovePersona(PersonaMenu* menu, int direction)
    {
        int count = menu->PersonaCount;
        int selectedIndex = menu->SelectedPersonaIndex;
        if (count <= 1 || count > NativeConstants.PersonaCount || selectedIndex < 0 || selectedIndex >= count)
        {
            return;
        }

        int targetIndex = (selectedIndex + direction + count) % count;
        int sourceSlot = GetPersonaSlot(menu, selectedIndex);
        int targetSlot = GetPersonaSlot(menu, targetIndex);
        if (sourceSlot < 0 || targetSlot < 0 || sourceSlot == targetSlot)
        {
            return;
        }

        Span<byte> temp = stackalloc byte[NativeConstants.PersonaRecordSize];
        byte* source = (byte*)(_personaStock + sourceSlot);
        byte* destination = (byte*)(_personaStock + targetSlot);
        new Span<byte>(source, NativeConstants.PersonaRecordSize).CopyTo(temp);
        new Span<byte>(destination, NativeConstants.PersonaRecordSize).CopyTo(new Span<byte>(source, NativeConstants.PersonaRecordSize));
        temp.CopyTo(new Span<byte>(destination, NativeConstants.PersonaRecordSize));

        short equipped = *(short*)_equippedPersonaSlot;
        if (equipped == sourceSlot)
        {
            *(short*)_equippedPersonaSlot = (short)targetSlot;
        }
        else if (equipped == targetSlot)
        {
            *(short*)_equippedPersonaSlot = (short)sourceSlot;
        }

        menu->SelectedPersonaIndex = (short)targetIndex;
        _refreshPersonaList?.Invoke((nint)menu);
        RefreshPersonaDisplay(menu, targetSlot);
        Utils.LogDebug($"Persona moved: row {selectedIndex}->{targetIndex}, stock {sourceSlot}->{targetSlot}.");
    }

    private void MoveSkill(PersonaMenu* menu, int direction)
    {
        int personaIndex = menu->SelectedPersonaIndex;
        int personaSlot = GetPersonaSlot(menu, personaIndex);
        if (personaSlot < 0 || menu->DisplayTask == 0)
        {
            return;
        }

        DisplayTask* displayTask = (DisplayTask*)menu->DisplayTask;
        if (displayTask->Inner == 0)
        {
            return;
        }

        SkillDisplayState* displayState = (SkillDisplayState*)displayTask->Inner;
        int selected = displayState->SkillCursor;

        ushort* skills = _personaStock[personaSlot].Skills;
        int learnedSkillCount = GetLearnedSkillCount(skills);
        if (learnedSkillCount <= 1 || selected < 0 || selected >= learnedSkillCount)
        {
            return;
        }

        int target = (selected + direction + learnedSkillCount) % learnedSkillCount;
        if (target == selected)
        {
            return;
        }

        ushort movedSkill = skills[selected];
        ushort displacedSkill = skills[target];

        byte* skillCache = (byte*)displayTask->Inner + NativeConstants.PersonaSkillsDisplayInfoOffset;
        PersonaDisplaySkill* cachedSkills = (PersonaDisplaySkill*)skillCache;
        ushort cachedSourceBefore = cachedSkills[selected].SkillId;
        ushort cachedTargetBefore = cachedSkills[target].SkillId;

        skills[selected] = displacedSkill;
        skills[target] = movedSkill;

        SwapCachedSkillEntries(displayTask->Inner, selected, target);
        displayState->SkillCursor = (sbyte)target;

        Utils.LogDebug($"Skill moved from slot {selected} to {target}.");
    }

    private static int GetPersonaSlot(PersonaMenu* menu, int visibleIndex)
    {
        if (menu == null || visibleIndex < 0 || visibleIndex >= menu->PersonaCount || visibleIndex >= NativeConstants.PersonaCount)
        {
            return -1;
        }

        int slot = menu->PersonaSlots[visibleIndex];
        return (uint)slot < NativeConstants.PersonaCount ? slot : -1;
    }

    private static int GetLearnedSkillCount(ushort* skills)
    {
        int count = 0;
        while (count < 8 && skills[count] != 0)
        {
            count++;
        }
        return count;
    }

    private static void SwapCachedSkillEntries(nint displayInner, int sourceIndex, int targetIndex)
    {
        byte* skillCache = (byte*)displayInner + NativeConstants.PersonaSkillsDisplayInfoOffset;
        int entrySize = sizeof(PersonaDisplaySkill);
        byte* source = skillCache + sourceIndex * entrySize;
        byte* target = skillCache + targetIndex * entrySize;

        Span<byte> temp = stackalloc byte[sizeof(PersonaDisplaySkill)];
        new Span<byte>(source, entrySize).CopyTo(temp);
        new Span<byte>(target, entrySize).CopyTo(new Span<byte>(source, entrySize));
        temp.CopyTo(new Span<byte>(target, entrySize));

        byte* newSkillsMask = skillCache + 0x62;
        byte sourceBit = (byte)(1 << sourceIndex);
        byte targetBit = (byte)(1 << targetIndex);
        bool sourceWasNew = (*newSkillsMask & sourceBit) != 0;
        bool targetWasNew = (*newSkillsMask & targetBit) != 0;
        *newSkillsMask = (byte)(*newSkillsMask & ~(sourceBit | targetBit));
        if (sourceWasNew)
        {
            *newSkillsMask |= targetBit;
        }
        if (targetWasNew)
        {
            *newSkillsMask |= sourceBit;
        }
    }

    private void RefreshPersonaDisplay(PersonaMenu* menu, int personaSlot)
    {
        if (_generateDisplay == null || (uint)personaSlot >= NativeConstants.PersonaCount || menu->DisplayTask == 0)
        {
            return;
        }

        _generateDisplay(menu->DisplayTask, NativeConstants.MaleProtagonist, (nint)(_personaStock + personaSlot), 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _input.Input -= OnInput;
        _input.Dispose();
    }

    [Function(CallingConventions.Microsoft)] private delegate void PersonaMenuControlDelegate(nint state, nint result, nint menu);
    [Function(CallingConventions.Microsoft)] private delegate void PersonaCycleInputDelegate(nint menu, nint state);
    [Function(CallingConventions.Microsoft)] private delegate void PersonaListRefreshDelegate(nint menu);
    [Function(CallingConventions.Microsoft)] private delegate void GenerateDisplayDelegate(nint displayTask, int partyMember, nint persona, int newSkillsMask);
}
