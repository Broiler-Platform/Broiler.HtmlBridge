using Broiler.JavaScript.Runtime;
using Broiler.JavaScript.Engine.Core;
using Broiler.JavaScript.BuiltIns.Function;
using Broiler.HtmlBridge.Logging;

namespace Broiler.HtmlBridge;

public sealed partial class ScriptEngine
{
    private JSValue JsScriptEngineQueueMicrotask001Core(in Arguments a, Action<Action> queueMicrotask)
            {
                if (a.Length == 0 || a[0] is not JSFunction fn)
                    throw JSEngine.NewTypeError("Callback must be a function");
                // Queued for the browsing context whose script called it: a frame's callback runs in
                // the frame's window context, not in whichever one is current when the queue drains;
                // and behind the promise jobs its script has already queued.
                queueMicrotask(() =>
                {
                    try
                    {
                        fn.InvokeFunction(new Arguments(JSUndefined.Value));
                    }
                    catch (Exception ex)
                    {
                        RenderLogger.LogError(LogCategory.JavaScript, "ScriptEngine.queueMicrotask", $"Callback error: {ex.Message}", ex);
                    }
                });
                return JSUndefined.Value;
            }

    private JSValue JsScriptEngineEval002Core(in Arguments _)
    {
        throw new InvalidOperationException("Refused to evaluate a string as JavaScript because 'unsafe-eval' is not an allowed source in the Content Security Policy.");
    }
}
