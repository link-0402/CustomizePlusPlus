using System.Linq.Expressions;
using System.Reflection;
using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Bridge;

/// <summary> One Customize+ TemplateChanged or ProfileChanged event, copied out. </summary>
/// <param name="Type"> The value of Customize+'s <c>TemplateChanged.Type</c> or <c>ProfileChanged.Type</c>. </param>
/// <param name="TypeName"> Its name ("Created", "UpdatedBone", ...). </param>
/// <param name="ItemId"> UniqueId of the template or profile the event names, <see cref="Guid.Empty"/> when it names none. </param>
internal readonly record struct CplusChange(int Type, string TypeName, Guid ItemId);

/// <summary>
/// Subscribes to Customize+'s TemplateChanged and ProfileChanged events and re-raises them as plain C# events.
/// The handlers are built as Customize+'s own <c>Luna.InAction&lt;Arguments&gt;</c> delegates with expression trees and subscribed at
/// the lowest priority, so they run after Customize+'s own handlers (file system, profile clean-up). Raised on whatever thread
/// Customize+ fires on, normally the framework thread. Our handlers never throw into Customize+ (its event rethrows).
/// </summary>
internal sealed class CplusEvents : IDisposable
{
    private readonly CplusBinding _binding;
    private readonly Action<string, Exception>? _onError;
    private readonly List<(CplusMember Unsubscribe, object Event, Delegate Handler)> _subscriptions = [];

    /// <param name="templateChanged"> Customize+'s live <c>TemplateChanged</c> service. </param>
    /// <param name="profileChanged"> Customize+'s live <c>ProfileChanged</c> service. </param>
    /// <param name="onError"> Gets exceptions thrown while forwarding (ours or a subscriber's). </param>
    public CplusEvents(CplusBinding binding, object templateChanged, object profileChanged, Action<string, Exception>? onError = null)
    {
        _binding = binding;
        _onError = onError;
        try
        {
            Subscribe(templateChanged, M.TcSubscribe, M.TcUnsubscribe, false);
            Subscribe(profileChanged, M.PcSubscribe, M.PcUnsubscribe, true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public event Action<CplusChange>? TemplateChanged;

    public event Action<CplusChange>? ProfileChanged;

    public void Dispose()
    {
        foreach (var (unsubscribe, @event, handler) in _subscriptions)
        {
            try
            {
                _binding.Call(unsubscribe, @event, handler);
            }
            catch (Exception ex)
            {
                //Customize+ may already be gone: its events dispose their locks
                ReportError($"Unsubscribing from {unsubscribe.TypeName} failed", ex);
            }
        }

        _subscriptions.Clear();
    }

    private void Subscribe(object @event, CplusMember subscribe, CplusMember unsubscribe, bool isProfile)
    {
        var parameters = ((MethodInfo)_binding.MemberOf(subscribe)).GetParameters();
        var handler = BuildHandler(parameters[0].ParameterType, isProfile);
        var lowest = Enum.ToObject(parameters[1].ParameterType, int.MinValue);
        _binding.Call(subscribe, @event, handler, lowest);
        _subscriptions.Add((unsubscribe, @event, handler));
    }

    //(in Arguments arguments) => this.OnChanged(isProfile, (object)arguments)
    private Delegate BuildHandler(Type delegateType, bool isProfile)
    {
        var argumentsType = delegateType.GetMethod("Invoke")!.GetParameters()[0].ParameterType; //Arguments&
        var arguments = Expression.Parameter(argumentsType, "arguments");
        var onChanged = typeof(CplusEvents).GetMethod(nameof(OnChanged), BindingFlags.NonPublic | BindingFlags.Instance)!;
        var body = Expression.Call(Expression.Constant(this), onChanged, Expression.Constant(isProfile),
            Expression.Convert(arguments, typeof(object)));
        return Expression.Lambda(delegateType, body, arguments).Compile();
    }

    private void OnChanged(bool isProfile, object arguments)
    {
        var name = isProfile ? "ProfileChanged" : "TemplateChanged";
        CplusChange change;
        try
        {
            var type = _binding.Get(isProfile ? M.PcArgsType : M.TcArgsType, arguments);
            var item = _binding.Get(isProfile ? M.PcArgsProfile : M.TcArgsTemplate, arguments);
            var id = item == null ? Guid.Empty : (Guid)_binding.Get(isProfile ? M.ProfileUniqueId : M.TemplateUniqueId, item)!;
            change = new CplusChange(Convert.ToInt32(type), type?.ToString() ?? string.Empty, id);
        }
        catch (Exception ex)
        {
            ReportError($"Reading a Customize+ {name} event failed", ex);
            return;
        }

        //one by one, so a throwing subscriber neither stops the others nor reaches Customize+
        foreach (var subscriber in (isProfile ? ProfileChanged : TemplateChanged)?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<CplusChange>)subscriber)(change);
            }
            catch (Exception ex)
            {
                ReportError($"A subscriber of the forwarded {name} event failed", ex);
            }
        }
    }

    private void ReportError(string what, Exception ex)
    {
        try
        {
            _onError?.Invoke(what, ex);
        }
        catch
        {
            //the error handler must not throw into Customize+ either
        }
    }
}
