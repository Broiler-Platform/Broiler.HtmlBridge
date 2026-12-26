using Broiler.CSS;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>The object behind the <c>getComputedStyle</c> declaration.</summary>
internal static partial class StyleDeclarationBinding
{
    /// <summary>
    /// The <c>getComputedStyle</c> declaration: an object with every property of a snapshot, under both of its
    /// names, that looks one up when a script reads it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>All of them used to be installed on it, for each call.</b> That took most of the time of a call, and a
    /// script reads one or two. It still happens once a script does anything but read: when it lists or copies the
    /// properties, writes, defines or deletes one, or freezes the object. From then on this is the ordinary object
    /// it used to be.
    /// </para>
    /// <para>
    /// <b>It is a <c>Proxy</c>, to which this supplies the traps.</b> The writable declarations are exotic objects,
    /// which is simpler. But in Broiler.JS a spread, a rest pattern and <c>JSON.stringify</c> take only the ordinary
    /// properties of one, and a copy of a computed style has to have them all.
    /// </para>
    /// <para>
    /// <b>It is built without a script</b>, unlike the other proxies of the bridge. Broiler.JS compiles a script again
    /// for each page. That takes longer than hundreds of calls, and nearly every page makes one.
    /// </para>
    /// </remarks>
    private sealed class ComputedDeclaration(
        IJsRealm realm, ProxyBuiltIns builtIns, Dictionary<string, string> computed) : IJsExotic
    {
        // The target of the proxy, which has no property until all of them are installed.
        private readonly JsValue _style = realm.NewObject();

        private bool _installed;
        private JsValue _members;
        private JsValue _get;
        private JsValue _has;

        internal JsValue Build() => builtIns.NewProxy(_style, this);

        /// <summary>The trap called <paramref name="name"/>. There is none any more once everything is installed.</summary>
        public bool TryGetNamed(string name, out JsValue value)
        {
            value = _installed ? JsValue.Missing : name switch
            {
                "get" => _get.IsMissing ? _get = realm.NewMethod(name, Get, 3) : _get,
                "has" => _has.IsMissing ? _has = realm.NewMethod(name, Has, 2) : _has,
                "getOwnPropertyDescriptor" or "ownKeys" or "set" or "defineProperty" or "deleteProperty"
                    or "preventExtensions" => realm.NewMethod(name, (in call) =>
                    {
                        Install();
                        return builtIns.Reflect(name, call.Arguments);
                    }),
                _ => JsValue.Missing,
            };
            return !value.IsMissing;
        }

        private JsValue Get(in JsCall call) =>
            call[1].IsString && Find(call[1].AsString) is { IsMissing: false } value
                ? value
                : builtIns.Reflect("get", call.Arguments);

        private JsValue Has(in JsCall call) =>
            call[1].IsString && !Find(call[1].AsString).IsMissing
                ? JsValue.True
                : builtIns.Reflect("has", call.Arguments);

        /// <summary>The member or the property that a script calls <paramref name="name"/>, or a missing value.</summary>
        /// <remarks>
        /// The map ignores the case of a name, which is right for <c>getPropertyValue</c>. Here <c>COLOR</c> is no
        /// property, and neither is <c>border-rightColor</c>.
        /// </remarks>
        private JsValue Find(string name)
        {
            if (NonCssNames.Contains(name) && realm.HasProperty(Members(), name))
                return realm.GetProperty(Members(), name);

            // This lookup also tells how the map spells the name.
            var properties = computed.GetAlternateLookup<ReadOnlySpan<char>>();
            if (properties.TryGetValue(name, out var property, out var text) && property == name)
                return JsValue.String(CssPriority.Strip(text));

            property = CssPropertyNames.ToCssPropertyName(name);
            return AttributeOf(property) == name && computed.TryGetValue(property, out text)
                ? JsValue.String(CssPriority.Strip(text))
                : JsValue.Missing;
        }

        /// <summary>The methods and accessors, on an object of their own. Reading a property needs none of them.</summary>
        private JsValue Members()
        {
            if (_members.IsMissing)
            {
                _members = realm.NewObject();
                DefineComputedMembers(realm, _members, computed);
            }

            return _members;
        }

        /// <summary>Installs what <see cref="Find"/> answers: the properties under their names, then the members.</summary>
        private void Install()
        {
            _installed = true;
            foreach (var (property, value) in computed)
            {
                var text = JsValue.String(CssPriority.Strip(value));
                realm.DefineValue(_style, property, text);
                if (AttributeOf(property) is { } attribute)
                    realm.DefineValue(_style, attribute, text);
            }

            foreach (var member in realm.OwnPropertyNames(Members()))
            {
                var name = JsValue.String(member);
                var descriptor = builtIns.Reflect("getOwnPropertyDescriptor", Members(), name);
                builtIns.Reflect("defineProperty", _style, name, descriptor);
            }
        }

        /// <summary>
        /// The camel-cased attribute of <paramref name="property"/>, or <see langword="null"/> when it has none
        /// beside its CSS name: it is a single word, or a custom property, which CSSOM gives no attribute.
        /// </summary>
        private static string? AttributeOf(string property)
        {
            var attribute = CssPropertyNames.ToDomPropertyName(property);
            return attribute != property && CssPropertyNames.ToCssPropertyName(attribute) == property ? attribute : null;
        }

        /// <inheritdoc />
        public bool TryGetIndex(uint index, out JsValue value)
        {
            value = JsValue.Missing;
            return false;
        }

        /// <inheritdoc />
        public bool TrySetNamed(string name, JsValue value) => false;

        /// <inheritdoc />
        public IReadOnlyList<string> SupportedNames => [];

        /// <inheritdoc />
        public uint IndexedLength => 0;
    }
}
