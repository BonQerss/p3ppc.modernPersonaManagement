using System.Runtime.InteropServices;

namespace p3ppc.modernPersonaManagement;

internal static class NativeConstants
{
    internal const int PersonaCount = 12;
    internal const int SkillInfoState = 9;
    internal const int MaleProtagonist = 1;
}

[StructLayout(LayoutKind.Explicit, Size = 0x34)]
internal unsafe struct PersonaRecord
{
    [FieldOffset(0x0C)] public fixed ushort Skills[8];
}

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct PersonaMenu
{
    [FieldOffset(0x38)] public fixed short PersonaSlots[NativeConstants.PersonaCount];
    [FieldOffset(0x50)] public short PersonaCount;
    [FieldOffset(0x54)] public short SelectedPersonaIndex;
    [FieldOffset(0x750)] public nint DisplayTask;
}

[StructLayout(LayoutKind.Explicit)]
internal struct DisplayTask
{
    [FieldOffset(0x48)] public nint Inner;
}

// The Persona status screen. The list at 0xA8 is what it draws, built from the Persona when the screen opens
[StructLayout(LayoutKind.Explicit)]
internal struct SkillDisplay
{
    [FieldOffset(0x00)] public nint Persona;
    [FieldOffset(0xA4)] public sbyte SkillCursor;
    [FieldOffset(0x10A)] public byte NewSkills;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DisplayedSkill
{
    private int _a, _b, _c;
}
