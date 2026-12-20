using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace StalkerGamma.Gui.Controls;

/// <summary>
/// Wraps a page's <see cref="DataTemplate"/> and builds its view once per view model, so going
/// back to a page finds it as it was left: scroll position, open expanders, typed text.
/// </summary>
/// <example>
/// <code>
/// &lt;c:PageTemplate&gt;
///     &lt;DataTemplate DataType="vm:InstallViewModel"&gt;&lt;v:InstallView/&gt;&lt;/DataTemplate&gt;
/// &lt;/c:PageTemplate&gt;
/// </code>
/// </example>
public sealed class PageTemplate : IDataTemplate
{
    [Content]
    public IDataTemplate? Template { get; set; }

    public bool Match(object? data) => data is not null && Template?.Match(data) == true;

    public Control? Build(object? data)
    {
        if (data is null || Template is null)
        {
            return null;
        }
        // A view still shown somewhere else (a second window, or the outgoing side of a page
        // transition) can't be given another parent, so that case gets a fresh view.
        if (_views.TryGetValue(data, out var cached) && cached.Parent is null && cached.GetVisualParent() is null)
        {
            return cached;
        }
        var view = Template.Build(data);
        if (view is not null)
        {
            _views.AddOrUpdate(data, view);
        }
        return view;
    }

    private readonly ConditionalWeakTable<object, Control> _views = new();
}
