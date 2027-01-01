using System.Globalization;
using Broiler.CSS;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>The object behind the <c>getComputedStyle</c> declaration.</summary>
internal static partial class StyleDeclarationBinding
{
    /// <summary>
    /// The <c>getComputedStyle</c> declaration: an object with every property of a style, under both of its names, and
    /// with the name of each at its index. It is live: whatever a script does with it, it asks <paramref name="read"/>
    /// what the style is then.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It looks a property up when a script reads it.</b> To install all of them took most of the time of a call, and a
    /// script reads one or two. They are installed once it does anything but read, such as to list or copy them. Then this
    /// is an ordinary object, which is the quickest to go through, until the style is another one.
    /// </para>
    /// <para>
    /// <b>It is a <c>Proxy</c>, to which this supplies the traps.</b> The writable declarations are exotic objects,
    /// which is simpler. But in Broiler.JS a spread, a rest pattern and <c>JSON.stringify</c> take only the ordinary
    /// properties of one, and a copy of a computed style has to have them all.
    /// </para>
    /// <para>
    /// <b>A script can change the object</b>, as it can an ordinary one, where a browser refuses. What it writes, defines or
    /// deletes is its own from then on, and the rest stays live. Only an object that takes no more properties, such as a
    /// frozen one, keeps the values it had: what such a proxy answers has to be what its target has.
    /// </para>
    /// <para>
    /// <b>It is built without a script</b>, unlike the other proxies of the bridge. Broiler.JS compiles a script again
    /// for each page. That takes longer than hundreds of calls, and nearly every page makes one.
    /// </para>
    /// </remarks>
    private sealed class ComputedDeclaration(
        IJsRealm realm, ProxyBuiltIns builtIns, Func<ComputedStyleValues> read) : IJsExotic
    {
        private readonly Dictionary<string, JsValue> _traps = new(StringComparer.Ordinal);

        // The target of the proxy. It has what is a script's own, and what is installed.
        private readonly JsValue _target = realm.NewObject();
        private readonly List<string> _installedNames = [];
        private ComputedStyleValues? _installed;
        private HashSet<string>? _ownOfScript;
        private bool _takesNoMore;
        private JsValue _members;

        internal JsValue Build() => builtIns.NewProxy(_target, this);

        /// <summary>The trap called <paramref name="name"/>. None is needed to read while the target has everything.</summary>
        public bool TryGetNamed(string name, out JsValue value)
        {
            // Asked before anything is done, so that nothing meets what was installed before a change.
            value = JsValue.Missing;
            if (_takesNoMore || HasTargetEverything() && name is "get" or "has" or "getOwnPropertyDescriptor" or "ownKeys")
                return false;
            if (_traps.TryGetValue(name, out value))
                return true;

            JsNativeFunction? trap = name switch
            {
                "get" => Get,
                "has" => Has,
                "getOwnPropertyDescriptor" => GetOwnPropertyDescriptor,
                "ownKeys" => OwnKeys,
                "set" => Set,
                "defineProperty" => DefineProperty,
                "deleteProperty" => DeleteProperty,
                "preventExtensions" => PreventExtensions,
                _ => null,
            };
            value = trap is null ? JsValue.Missing : _traps[name] = realm.NewMethod(name, trap);
            return trap is not null;
        }

        private JsValue Get(in JsCall call) =>
            Find(call[1]) is { IsMissing: false } value ? value : builtIns.Reflect("get", call.Arguments);

        private JsValue Has(in JsCall call) =>
            Find(call[1]).IsMissing ? builtIns.Reflect("has", call.Arguments) : JsValue.True;

        private JsValue GetOwnPropertyDescriptor(in JsCall call) => OnTarget("getOwnPropertyDescriptor", in call);

        private JsValue OwnKeys(in JsCall call)
        {
            Install();
            return builtIns.Reflect("ownKeys", call.Arguments);
        }

        /// <summary>
        /// A write. The object that it is for can be another one, which has this one as its prototype, and then this one
        /// stays as it is. Otherwise the write goes on to <see cref="DefineProperty"/>.
        /// </summary>
        private JsValue Set(in JsCall call) => OnTarget("set", in call);

        private JsValue DefineProperty(in JsCall call)
        {
            // What the descriptor says nothing about stays as it is.
            var isDefined = OnTarget("defineProperty", in call);
            GiveToScript(call[1]);
            return isDefined;
        }

        private JsValue DeleteProperty(in JsCall call)
        {
            GiveToScript(call[1]);
            return builtIns.Reflect("deleteProperty", call.Arguments);
        }

        private JsValue PreventExtensions(in JsCall call)
        {
            Install();
            _takesNoMore = true;
            return builtIns.Reflect("preventExtensions", call.Arguments);
        }

        /// <summary>Does <paramref name="trap"/> with the property as the target has it, where it is put first if it is one of the style's.</summary>
        private JsValue OnTarget(string trap, in JsCall call)
        {
            if (!Find(call[1]).IsMissing)
                Install();
            return builtIns.Reflect(trap, call.Arguments);
        }

        private void GiveToScript(JsValue key)
        {
            if (key.IsString)
                (_ownOfScript ??= new(StringComparer.Ordinal)).Add(key.AsString);
        }

        private bool IsOwnOfScript(string name) => _ownOfScript is not null && _ownOfScript.Contains(name);

        /// <summary>
        /// Whether the target has all that <see cref="Find"/> answers. If it has what was there before a change, that is
        /// taken away.
        /// </summary>
        private bool HasTargetEverything()
        {
            if (_installed is null)
                return false;

            var values = read();
            if (!ReferenceEquals(_installed, values))
                Uninstall();
            return ReferenceEquals(_installed, values) && !IsEmpty(values);
        }

        /// <summary>Whether <see cref="Find"/> knows more properties than <paramref name="values"/> has: each is empty.</summary>
        private static bool IsEmpty(ComputedStyleValues values) => ReferenceEquals(values, ComputedStyleValues.OfElementNotInPage);

        /// <summary>Puts on the target what it is to list: the name at each index, the properties under their names, and the members.</summary>
        private void Install()
        {
            var values = read();
            if (ReferenceEquals(_installed, values))
                return;

            Uninstall();
            for (var i = 0; i < values.Names.Count; i++)
            {
                if (IsNew(i.ToString(CultureInfo.InvariantCulture)))
                    realm.DefineIndex(_target, (uint)i, JsValue.String(values.Names[i]), JsPropertyFlags.Enumerable | JsPropertyFlags.Configurable);
            }

            foreach (var (property, value) in values.Properties)
            {
                var text = JsValue.String(CssPriority.Strip(value));
                if (IsNew(property))
                    realm.DefineValue(_target, property, text);
                if (AttributeOf(property) is { } attribute && IsNew(attribute))
                    realm.DefineValue(_target, attribute, text);
            }

            foreach (var member in realm.OwnPropertyNames(Members()))
            {
                if (!IsNew(member))
                    continue;
                var name = JsValue.String(member);
                builtIns.Reflect("defineProperty", _target, name, builtIns.Reflect("getOwnPropertyDescriptor", Members(), name));
            }

            _installed = values;

            bool IsNew(string name)
            {
                if (IsOwnOfScript(name))
                    return false;
                _installedNames.Add(name);
                return true;
            }
        }

        private void Uninstall()
        {
            // Not with the realm's own DeleteProperty, which does not find what is at an index.
            foreach (var name in _installedNames)
            {
                if (!IsOwnOfScript(name))
                    builtIns.Reflect("deleteProperty", _target, JsValue.String(name));
            }

            _installedNames.Clear();
            _installed = null;
        }

        /// <summary>
        /// The member, the property or the name at an index that a script calls <paramref name="key"/>, or a missing value,
        /// also for what is the script's own.
        /// </summary>
        /// <remarks>
        /// The style ignores the case of a name, which is right for <c>getPropertyValue</c>. Here <c>COLOR</c> is no
        /// property, and neither is <c>border-rightColor</c>.
        /// </remarks>
        private JsValue Find(JsValue key)
        {
            if (!key.IsString)
                return JsValue.Missing;

            var name = key.AsString;
            if (IsOwnOfScript(name))
                return JsValue.Missing;
            if (NonCssNames.Contains(name) && realm.HasProperty(Members(), name))
                return realm.GetProperty(Members(), name);

            var values = read();
            if (TryGetIndex(name, out var index))
                return index < values.Names.Count ? JsValue.String(values.Names[(int)index]) : JsValue.Missing;

            // This lookup also tells how the style spells the name.
            var properties = values.Properties.GetAlternateLookup<ReadOnlySpan<char>>();
            if (properties.TryGetValue(name, out var property, out var text) && property == name)
                return JsValue.String(CssPriority.Strip(text));

            property = CssPropertyNames.ToCssPropertyName(name);
            if (AttributeOf(property) == name && values.Properties.TryGetValue(property, out text))
                return JsValue.String(CssPriority.Strip(text));

            // An empty style does not list the likes of border or -webkit-transform, which others have where they are declared.
            return IsEmpty(values) && (property == name || AttributeOf(property) == name) &&
                   !RuleDeclarationEdits.IsCustom(property) && IsKnownProperty(property)
                ? JsValue.String(string.Empty)
                : JsValue.Missing;
        }

        /// <summary>The methods and accessors, on an object of their own. Reading a property needs none of them.</summary>
        private JsValue Members()
        {
            if (_members.IsMissing)
            {
                _members = realm.NewObject();
                DefineComputedMembers(realm, _members, read);
            }

            return _members;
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

        /// <summary>The index that <paramref name="name"/> is, which no CSS property starts like.</summary>
        private static bool TryGetIndex(string name, out uint index)
        {
            index = 0;
            return name.Length > 0 && char.IsAsciiDigit(name[0]) && (name[0] != '0' || name.Length == 1) &&
                   uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out index);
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
