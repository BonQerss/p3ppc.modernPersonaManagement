using Reloaded.Mod.Interfaces;
using System.Reflection;

namespace p3ppc.modernPersonaManagement;

internal sealed class InputLibraryBridge : IDisposable
{
    private const string InterfaceAssemblyName = "p3ppc.InputLibrary.Interfaces";
    private const string InterfaceTypeName = "p3ppc.InputLibrary.Interfaces.IInputHook";

    private readonly IModLoader _modLoader;
    private object? _target;
    private EventInfo? _event;
    private Delegate? _handler;
    private bool _disposed;

    internal event Action<int, bool, bool>? Input;

    internal InputLibraryBridge(IModLoader modLoader) => _modLoader = modLoader;

    internal bool TryStart()
    {
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_handler != null)
            {
                return true;
            }

            MethodInfo getControllerDefinition = FindGetControllerMethod();
            var candidates = AppDomain.CurrentDomain.GetAssemblies().Where(x => string.Equals(x.GetName().Name, InterfaceAssemblyName, StringComparison.OrdinalIgnoreCase)).Select(x => x.GetType(InterfaceTypeName, false, false)).Where(x => x != null).Cast<Type>().ToArray();

            if (candidates.Length == 0)
            {
                throw new InvalidOperationException("P3P Input Library is loaded, but IInputHook was not found.");
            }

            foreach (Type interfaceType in candidates)
            {
                MethodInfo getController = getControllerDefinition.MakeGenericMethod(interfaceType);
                object? weakController = getController.Invoke(_modLoader, null);
                if (weakController == null || !TryGetWeakTarget(weakController, out object? target) || target == null)
                {
                    continue;
                }

                EventInfo? inputEvent = interfaceType.GetEvent("OnInput");
                if (inputEvent?.EventHandlerType == null)
                {
                    continue;
                }

                MethodInfo receive = GetType().GetMethod(nameof(Receive), BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingMethodException(nameof(InputLibraryBridge), nameof(Receive));
                Delegate handler = Delegate.CreateDelegate(inputEvent.EventHandlerType, this, receive, throwOnBindFailure: true) ?? throw new InvalidOperationException("Could not create the Input Library event delegate.");

                inputEvent.AddEventHandler(target, handler);
                _target = target;
                _event = inputEvent;
                _handler = handler;
                return true;
            }

            throw new InvalidOperationException("P3P Input Library is loaded, but IInputHook is unavailable.");
        }
        catch (Exception exception)
        {
            Utils.LogError("Could not connect to P3P Input Library.", exception);
            return false;
        }
    }

    private static MethodInfo FindGetControllerMethod()
    {
        MethodInfo? method = new[] { typeof(IModLoader) }.Concat(typeof(IModLoader).GetInterfaces()).SelectMany(x => x.GetMethods()).FirstOrDefault(x => x.Name == "GetController" && x.IsGenericMethodDefinition && x.GetGenericArguments().Length == 1 && x.GetParameters().Length == 0);
        return method ?? throw new MissingMethodException(typeof(IModLoader).FullName, "GetController<T>()");
    }

    private static bool TryGetWeakTarget(object weakController, out object? target)
    {
        MethodInfo? tryGetTarget = weakController.GetType().GetMethod("TryGetTarget", BindingFlags.Instance | BindingFlags.Public);

        if (tryGetTarget == null)
        {
            target = null;
            return false;
        }

        object?[] arguments = { null };
        bool success = tryGetTarget.Invoke(weakController, arguments) is true;
        target = arguments[0];
        return success && target != null;
    }

    private void Receive(int input, bool risingEdge, bool controlType) => Input?.Invoke(input, risingEdge, controlType);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_event != null && _target != null && _handler != null)
        {
            _event.RemoveEventHandler(_target, _handler);
        }

        _handler = null;
        _event = null;
        _target = null;
    }
}
