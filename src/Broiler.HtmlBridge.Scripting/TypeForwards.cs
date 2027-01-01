using System.Runtime.CompilerServices;

using Broiler.HtmlBridge;

// What every script engine shares has moved to Broiler.HtmlBridge.Scripting.Core. An assembly that was compiled against
// this one finds it there.
[assembly: TypeForwardedTo(typeof(IInteractiveScriptEngine))]
[assembly: TypeForwardedTo(typeof(InteractiveSession))]
[assembly: TypeForwardedTo(typeof(IScriptEngine))]
[assembly: TypeForwardedTo(typeof(IScriptEventLoop))]
[assembly: TypeForwardedTo(typeof(IScriptExecutor))]
[assembly: TypeForwardedTo(typeof(IScriptProfiling))]
[assembly: TypeForwardedTo(typeof(ITypedScriptEngine))]
