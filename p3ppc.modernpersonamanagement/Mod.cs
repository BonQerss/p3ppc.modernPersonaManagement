using p3ppc.modernPersonaManagement.Configuration;
using p3ppc.modernPersonaManagement.Template;
using Reloaded.Mod.Interfaces;

namespace p3ppc.modernPersonaManagement;

public sealed class Mod : ModBase
{
    private readonly SkillReordering? _reordering;

    public Mod(ModContext context)
    {
        if (!Utils.Initialise(context.Logger, context.Configuration, context.ModLoader))
        {
            return;
        }

        if (context.Hooks == null)
        {
            Utils.LogError("Reloaded.Hooks is unavailable.");
            return;
        }

        _reordering = new SkillReordering(context.Hooks, context.ModLoader);
    }

    public override void ConfigurationUpdated(Config configuration)
    {
        Utils.UpdateConfiguration(configuration);
    }

#pragma warning disable CS8618
    public Mod() { }
#pragma warning restore CS8618
}
