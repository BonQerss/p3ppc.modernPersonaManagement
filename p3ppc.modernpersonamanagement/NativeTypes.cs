using System.Runtime.InteropServices;

namespace p3ppc.modernPersonaManagement;

internal static class NativeConstants
{
    internal const int PersonaCount = 12;
    internal const int PersonaRecordSize = 0x34;
    internal const int PersonaListState = 6;
    internal const int SkillInfoState = 9;
    internal const int MaleProtagonist = 1;
    internal const int PersonaSkillsDisplayInfoOffset = 0xA8;
    internal const int PersonaDisplaySkillSize = 0x0C;
}

[StructLayout(LayoutKind.Explicit, Size = NativeConstants.PersonaRecordSize)]
internal unsafe struct PersonaRecord
{
    [FieldOffset(0x00)] public byte IsRegistered;
    [FieldOffset(0x02)] public short PersonaId;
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

[StructLayout(LayoutKind.Explicit)]
internal struct SkillDisplayState
{

    [FieldOffset(0xA4)] public sbyte SkillCursor;
}

[StructLayout(LayoutKind.Explicit, Size = NativeConstants.PersonaDisplaySkillSize)]
internal struct PersonaDisplaySkill
{
    [FieldOffset(0x02)] public ushort SkillId;
}
