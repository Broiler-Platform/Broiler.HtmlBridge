using System.Text;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// <c>FormData</c> (XMLHttpRequest Standard §5): names with a string or a file each, in the order that they came in.
/// </summary>
/// <remarks>
/// <b>Its members are on <c>FormData.prototype</c>, and it says that it is a <c>FormData</c></b>, as in a browser. They were
/// put on each object, where they looked like something it holds: <c>new URLSearchParams(formData)</c> sent the source of its
/// methods, a library that goes by <c>Object.prototype.toString</c> sent <c>{}</c>, and a polyfill that found nothing on the
/// prototype took the interface's place.
/// </remarks>
internal sealed partial class FetchBinding
{
    /// <summary>What a <c>FormData</c> holds, and who is told when a script changes that. Live, so what the page appends
    /// later is sent as well.</summary>
    private sealed record FormDataState(List<KeyValuePair<string, JsValue>> Entries, Action<FormDataEdit>? OnEdit);

    // Both belong to the realm in use, and are set when the fetch surface is installed: FormData.prototype, and what makes an
    // iterator of a next().
    private JsValue _formDataPrototype, _formDataIterator;

    /// <summary>
    /// A <c>FormData</c> holding <paramref name="entries"/>, reporting every <c>append</c>, <c>set</c> and
    /// <c>delete</c> made to it through <paramref name="onEdit"/> -- what a form's submission hands its
    /// <c>formdata</c> listeners, so what they change can reach the host's entry list.
    /// </summary>
    internal JsValue CreateFormData(IJsRealm realm, IEnumerable<FormEntry> entries, Action<FormDataEdit>? onEdit) =>
        CreateFormDataObject(realm,
            entries.Select(entry => new KeyValuePair<string, JsValue>(WellFormed(entry.Name),
                !entry.IsFile ? JsValue.String(WellFormed(entry.Value))
                : entry.FileObject.IsObject ? entry.FileObject
                : _host.EmptyEntryFile(realm))),
            onEdit);

    // Each entry's value is a string or a file (a blob a page appended, or a file input's), as a browser's is.
    private JsValue CreateFormDataObject(
        IJsRealm realm, IEnumerable<KeyValuePair<string, JsValue>> entries, Action<FormDataEdit>? onEdit = null)
    {
        var formData = realm.NewObject();
        realm.SetPrototype(formData, _formDataPrototype);
        _formData.AddOrUpdate(IdentityOf(formData), new FormDataState([.. entries], onEdit));
        return formData;
    }

    // What formData() reads out of a body that is application/x-www-form-urlencoded.
    private JsValue ParseFormData(IJsRealm realm, byte[] body) =>
        CreateFormDataObject(realm, DecodeUtf8(body).Split('&', StringSplitOptions.RemoveEmptyEntries).Select(static segment =>
        {
            var separatorIndex = segment.IndexOf('=');
            var rawName = separatorIndex >= 0 ? segment[..separatorIndex] : segment;
            var rawValue = separatorIndex >= 0 ? segment[(separatorIndex + 1)..] : string.Empty;
            return new KeyValuePair<string, JsValue>(DecodeFormComponent(rawName), JsValue.String(DecodeFormComponent(rawValue)));
        }));

    /// <summary>Puts the members of <c>FormData</c> on the prototype of <paramref name="constructor"/>.</summary>
    private void InstallFormDataMembers(IJsRealm realm, JsValue constructor)
    {
        var prototype = _formDataPrototype = realm.GetProperty(constructor, "prototype");

        realm.DefineMethod(prototype, "append", 2, (in call) =>
        {
            var data = FormDataOf(in call, "append", 2);
            var (name, value) = (EntryName(in call), EntryValue(in call));
            data.Entries.Add(new(name, value));
            data.OnEdit?.Invoke(new FormDataEdit(FormDataEditKind.Append, name, EditValue(value)));
            return JsValue.Undefined;
        });

        realm.DefineMethod(prototype, "delete", 1, (in call) =>
        {
            var data = FormDataOf(in call, "delete", 1);
            var name = EntryName(in call);
            data.Entries.RemoveAll(entry => entry.Key == name);
            data.OnEdit?.Invoke(new FormDataEdit(FormDataEditKind.Delete, name));
            return JsValue.Undefined;
        });

        realm.DefineMethod(prototype, "get", 1, (in call) =>
        {
            var data = FormDataOf(in call, "get", 1);
            var name = EntryName(in call);
            return data.Entries.FirstOrDefault(entry => entry.Key == name, new(name, JsValue.Null)).Value;
        });

        realm.DefineMethod(prototype, "getAll", 1, (in call) =>
        {
            var data = FormDataOf(in call, "getAll", 1);
            var name = EntryName(in call);
            return call.Realm.NewArray([.. data.Entries.Where(entry => entry.Key == name).Select(static entry => entry.Value)]);
        });

        realm.DefineMethod(prototype, "has", 1, (in call) =>
        {
            var data = FormDataOf(in call, "has", 1);
            var name = EntryName(in call);
            return JsValue.Boolean(data.Entries.Any(entry => entry.Key == name));
        });

        // The first entry of the name takes the value, and the others go.
        realm.DefineMethod(prototype, "set", 2, (in call) =>
        {
            var data = FormDataOf(in call, "set", 2);
            var (name, value) = (EntryName(in call), EntryValue(in call));
            var first = data.Entries.FindIndex(entry => entry.Key == name);
            if (first < 0)
            {
                data.Entries.Add(new(name, value));
            }
            else
            {
                data.Entries[first] = new(name, value);
                for (var i = data.Entries.Count - 1; i > first; i--)
                {
                    if (data.Entries[i].Key == name)
                        data.Entries.RemoveAt(i);
                }
            }

            data.OnEdit?.Invoke(new FormDataEdit(FormDataEditKind.Set, name, EditValue(value)));
            return JsValue.Undefined;
        });

        // The callback may change the entries, which are gone through as they are then.
        realm.DefineMethod(prototype, "forEach", 1, (in call) =>
        {
            var data = FormDataOf(in call, "forEach", 1);
            if (!call[0].IsFunction)
                throw call.Realm.Error(JsErrorKind.TypeError, "Failed to execute 'forEach' on 'FormData': parameter 1 is not of type 'Function'.");
            for (var i = 0; i < data.Entries.Count; i++)
                call.Realm.Invoke(call[0], call.Length > 1 ? call[1] : JsValue.Undefined, [data.Entries[i].Value, JsValue.String(data.Entries[i].Key), call.This]);
            return JsValue.Undefined;
        });

        realm.DefineMethod(prototype, "entries", 0, (in call) =>
            Iterate(in call, "entries", static (realm, entry) => realm.NewArray([JsValue.String(entry.Key), entry.Value])));
        realm.DefineMethod(prototype, "keys", 0, (in call) => Iterate(in call, "keys", static (_, entry) => JsValue.String(entry.Key)));
        realm.DefineMethod(prototype, "values", 0, (in call) => Iterate(in call, "values", static (_, entry) => entry.Value));

        // Only script can name a symbol. An array's iterator would lead to Iterator.prototype too, but of whichever page makes
        // one the engine keeps all there is until the process ends (JSGenerator.IteratorPrototypes).
        _formDataIterator = realm.Invoke(realm.EvaluateHostScript("""
            (function (prototype) {
                Object.defineProperty(prototype, Symbol.iterator, { value: prototype.entries, writable: true, configurable: true });
                Object.defineProperty(prototype, Symbol.toStringTag, { value: 'FormData', configurable: true });
                var iteratorPrototype = Object.create(Iterator.prototype);
                Object.defineProperty(iteratorPrototype, Symbol.toStringTag, { value: 'FormData Iterator', configurable: true });
                return function (next) {
                    var iterator = Object.create(iteratorPrototype);
                    iterator.next = next;
                    return iterator;
                };
            })
            """, "polyfill:formdata"), JsValue.Undefined, [prototype]);
    }

    // The FormData that a method was called on, with as many arguments as it needs.
    private FormDataState FormDataOf(in JsCall call, string method, int required)
    {
        if (!call.This.IsObject || !_formData.TryGetValue(IdentityOf(call.This), out var data))
            throw call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");
        if (call.Length < required)
        {
            throw call.Realm.Error(JsErrorKind.TypeError,
                $"Failed to execute '{method}' on 'FormData': {required} argument{(required == 1 ? "" : "s")} required, but only {call.Length} present.");
        }

        return data;
    }

    // What a host replaying a listener's change submits for the value: a string, or a file's name,
    // which is what a URL-encoded submission sends for a file.
    private string EditValue(JsValue value) => value.IsString ? value.AsString! : _host.FileNameOf(value) ?? string.Empty;

    private static string EntryName(in JsCall call) => WellFormed(call.Realm.ToJsString(call[0]));

    private JsValue EntryValue(in JsCall call)
    {
        var value = _host.FormDataEntryValue(call.Realm, call[1], call.Length > 2 && !call[2].IsUndefined ? call.Realm.ToJsString(call[2]) : null);
        return value.IsString ? JsValue.String(WellFormed(value.AsString!)) : value;
    }

    // A USVString, as every name and text in here is: half of a surrogate pair, as a field's maxlength leaves of an emoji, is
    // U+FFFD.
    private static string WellFormed(string text) =>
        text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') < 0 ? text : Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));

    // An iterator over the entries as they are when it gets to them.
    private JsValue Iterate(in JsCall call, string method, Func<IJsRealm, KeyValuePair<string, JsValue>, JsValue> select)
    {
        var entries = FormDataOf(in call, method, 0).Entries;
        var next = 0;
        return call.Realm.Invoke(_formDataIterator, JsValue.Undefined, [call.Realm.NewMethod("next", (in step) =>
        {
            var result = step.Realm.NewObject();
            var isDone = next >= entries.Count;
            step.Realm.DefineValue(result, "value", isDone ? JsValue.Undefined : select(step.Realm, entries[next++]));
            step.Realm.DefineValue(result, "done", JsValue.Boolean(isDone));
            return result;
        })]);
    }
}
