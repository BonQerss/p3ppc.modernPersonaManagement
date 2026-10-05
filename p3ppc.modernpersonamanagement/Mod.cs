using p3ppc.modernPersonaManagement.Configuration;
using p3ppc.modernPersonaManagement.Template;
using Reloaded.Mod.Interfaces;

namespace p3ppc.modernPersonaManagement;

public sealed class Mod : ModBase
{
    private readonly PersonaManagementController? _controller;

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

        _controller = new PersonaManagementController(context.Hooks, context.ModLoader);
        _controller.Initialise();
    }

    public override void ConfigurationUpdated(Config configuration)
    {
        Utils.UpdateConfiguration(configuration);
    }

#pragma warning disable CS8618
    public Mod() { }
#pragma warning restore CS8618
}
