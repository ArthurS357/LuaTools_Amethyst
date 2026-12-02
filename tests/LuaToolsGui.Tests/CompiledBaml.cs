using System.Windows;
using System.Windows.Baml2006;
using System.Xaml;

namespace LuaToolsGui.Tests;

/// <summary>
/// Loads XAML the way the exe does: the COMPILED BAML embedded in LuaTools.dll, read by WPF's own
/// <see cref="Baml2006Reader"/> and loader. Never the source through <c>XamlReader.Parse</c>: the text parser and the
/// BAML loader disagree on some markup (1.9.0 crashed at startup on a lone <c>&lt;StaticResource&gt;</c> in
/// <c>&lt;Style.Resources&gt;</c> that every source-parsing test accepted).
///
/// <para>
/// The bytes pass through unchanged except for three things a test host needs: the root of a page becomes its WPF base
/// class (pages need view models to construct), <c>x:ConnectionId</c> is dropped (it wires names and handlers into the
/// code-behind, which is not there), and <c>pack://application:,,,/Themes/</c> names LuaTools explicitly (it resolves
/// against the APPLICATION assembly: LuaTools.dll in the exe, the test host here).
/// </para>
/// </summary>
internal static class CompiledBaml
{
    private const string AppThemes = "pack://application:,,,/Themes/";
    private const string LuaToolsThemes = "pack://application:,,,/LuaTools;component/Themes/";

    /// <summary>A reader over the BAML compiled from <paramref name="path"/> (e.g. "Views/HomeView.xaml").</summary>
    public static Baml2006Reader Open(string path)
    {
        // Asked for by its .xaml name, like LoadComponent does: WPF serves the embedded .baml for it.
        var part = Application.GetResourceStream(new Uri("/LuaTools;component/" + path, UriKind.Relative))
            ?? throw new InvalidOperationException($"{path} is not compiled into LuaTools.dll.");
        if (part.ContentType != "application/baml+xml")
        {
            part.Stream.Dispose();
            throw new InvalidOperationException($"expected compiled BAML for {path}, got {part.ContentType}.");
        }
        try
        {
            return new Baml2006Reader(part.Stream);
        }
        catch
        {
            part.Stream.Dispose();
            throw;
        }
    }

    /// <summary>A page or dialog loaded from its compiled BAML, as an instance of its WPF base class.</summary>
    public static FrameworkElement LoadView(string path)
    {
        using var baml = Open(path);
        return (FrameworkElement)Load(baml, namespaces: [], asLooseElement: true);
    }

    /// <summary>
    /// Loads the nodes of <paramref name="from"/> (a whole document or a subtree). <paramref name="namespaces"/> are the
    /// enclosing xmlns a subtree needs: deferred content resolves prefixes in text values (AncestorType=ui:...) at load.
    /// </summary>
    public static object Load(System.Xaml.XamlReader from, IEnumerable<NamespaceDeclaration> namespaces, bool asLooseElement)
    {
        var nodes = new XamlNodeList(from.SchemaContext);
        using (var writer = nodes.Writer)
        {
            foreach (var ns in namespaces)
                writer.WriteNamespace(ns);
            Copy(from, writer, asLooseElement);
        }
        using var reader = nodes.GetReader();
        return System.Windows.Markup.XamlReader.Load(reader);
    }

    private static void Copy(System.Xaml.XamlReader from, System.Xaml.XamlWriter to, bool asLooseElement)
    {
        bool rootSeen = false;
        XamlMember? member = null;
        while (from.Read())
        {
            switch (from.NodeType)
            {
                case XamlNodeType.StartObject when asLooseElement && !rootSeen:
                    rootSeen = true;
                    to.WriteStartObject(from.SchemaContext.GetXamlType(WpfBase(from.Type.UnderlyingType)));
                    continue;
                case XamlNodeType.StartMember when asLooseElement
                    && (from.Member == XamlLanguage.ConnectionId || from.Member == XamlLanguage.Class):
                    SkipMember(from);
                    continue;
                case XamlNodeType.StartMember:
                    member = from.Member;
                    break;
                case XamlNodeType.EndMember:
                    member = null;
                    break;
                case XamlNodeType.Value when member?.Name == nameof(ResourceDictionary.Source)
                    && SourceText(from.Value) is { } uri && uri.StartsWith(AppThemes, StringComparison.Ordinal):
                    to.WriteValue(LuaToolsThemes + uri[AppThemes.Length..]); // a string: the writer converts it to the Uri
                    continue;
            }
            to.WriteNode(from);
        }
    }

    /// <summary>The nearest base class outside LuaTools: the code-behind constructor never runs.</summary>
    private static Type WpfBase(Type type)
    {
        while (type.Assembly == typeof(LuaToolsGui.App).Assembly)
            type = type.BaseType ?? throw new InvalidOperationException($"{type} has no base type outside LuaTools.");
        return type;
    }

    /// <summary>Consumes a member through its matching EndMember.</summary>
    private static void SkipMember(System.Xaml.XamlReader from)
    {
        int depth = 1;
        while (depth > 0 && from.Read())
        {
            if (from.NodeType == XamlNodeType.StartMember) depth++;
            else if (from.NodeType == XamlNodeType.EndMember) depth--;
        }
    }

    /// <summary>BAML hands a Source value over as an internal TypeConverterMarkupExtension holding the text.</summary>
    private static string? SourceText(object? value) =>
        value as string
        ?? value?.GetType()
            .GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Select(f => f.GetValue(value))
            .OfType<string>()
            .FirstOrDefault();
}
