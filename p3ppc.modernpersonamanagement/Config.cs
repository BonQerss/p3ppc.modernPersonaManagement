using System.ComponentModel;
using p3ppc.modernPersonaManagement.Template.Configuration;

namespace p3ppc.modernPersonaManagement.Configuration;

public sealed class Config : Configurable<Config>
{
    [Category("General")]
    [DisplayName("Debug Logging")]
    [Description("Logs additional diagnostic information to the Reloaded-II console.")]
    [DefaultValue(false)]
    public bool DebugEnabled { get; set; } = false;
}

public sealed class ConfiguratorMixin : ConfiguratorMixinBase
{
}
